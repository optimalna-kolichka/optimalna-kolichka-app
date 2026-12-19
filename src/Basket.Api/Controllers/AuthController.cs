
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly UserManager<IdentityUser> _userManager;
    private readonly SignInManager<IdentityUser> _signInManager;
    private readonly RoleManager<IdentityRole> _roleManager;

    public AuthController(
        UserManager<IdentityUser> userManager,
        SignInManager<IdentityUser> signInManager,
        RoleManager<IdentityRole> roleManager)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _roleManager = roleManager;
    }

    // Сесията се определя от удостоверената cookie самоличност, не от клиента.
    [AllowAnonymous]
    [HttpGet("me")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Me()
    {
        var authenticated = User.Identity?.IsAuthenticated == true;
        return Ok(new
        {
            isAuthenticated = authenticated,
            userId = authenticated ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null,
            userName = authenticated ? User.Identity?.Name : null,
            isAdmin = authenticated && User.IsInRole("Admin")
        });
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register(
        [FromBody] RegisterRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.UserName) ||
            string.IsNullOrWhiteSpace(request.Email) ||
            string.IsNullOrWhiteSpace(request.Password))
        {
            return Error(400, "INVALID_REGISTRATION",
                "Username, email and password are required.");
        }

        if (!new EmailAddressAttribute().IsValid(request.Email))
        {
            return Error(400, "INVALID_EMAIL",
                "The email address is invalid.");
        }

        if (await _userManager.FindByNameAsync(request.UserName) is not null ||
            await _userManager.FindByEmailAsync(request.Email) is not null)
        {
            return Error(400, "USER_ALREADY_EXISTS",
                "Username or email is already in use.");
        }

        var user = new IdentityUser
        {
            UserName = request.UserName.Trim(),
            Email = request.Email.Trim(),
            EmailConfirmed = false
        };

        var result = await _userManager.CreateAsync(
            user, request.Password);

        if (!result.Succeeded)
        {
            var passwordErrors = result.Errors.Any(e =>
                e.Code.StartsWith("Password", StringComparison.Ordinal));

            var code = passwordErrors
                ? "WEAK_PASSWORD"
                : "REGISTRATION_FAILED";

            return Error(400, code,
                string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        if (!await _roleManager.RoleExistsAsync("User"))
        {
            var roleResult = await _roleManager.CreateAsync(
                new IdentityRole("User"));

            if (!roleResult.Succeeded)
            {
                await _userManager.DeleteAsync(user);

                return Error(500, "ROLE_CREATION_FAILED",
                    "Could not initialize the User role.");
            }
        }

        var addRoleResult = await _userManager.AddToRoleAsync(user, "User");

        if (!addRoleResult.Succeeded)
        {
            await _userManager.DeleteAsync(user);

            return Error(500, "ROLE_ASSIGNMENT_FAILED",
                "Could not assign the User role.");
        }

        await _signInManager.SignInAsync(user, isPersistent: false);

        return NoContent();
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.UserName) ||
            string.IsNullOrWhiteSpace(request.Password))
        {
            return Error(401, "INVALID_CREDENTIALS",
                "Invalid username or password.");
        }

        var user = await _userManager.FindByNameAsync(request.UserName);

        if (user is null)
        {
            return Error(401, "INVALID_CREDENTIALS",
                "Invalid username or password.");
        }

        var result = await _signInManager.PasswordSignInAsync(
            user,
            request.Password,
            isPersistent: false,
            lockoutOnFailure: false);

        if (!result.Succeeded)
        {
            return Error(401, "INVALID_CREDENTIALS",
                "Invalid username or password.");
        }

        return NoContent();
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return NoContent();
    }

    private ObjectResult Error(
        int status,
        string errorCode,
        string detail)
    {
        var problem = new ProblemDetails
        {
            Status = status,
            Title = status == 401
                ? "Authentication failed"
                : "Request failed",
            Detail = detail
        };

        problem.Extensions["errorCode"] = errorCode;

        return StatusCode(status, problem);
    }
}

public sealed record RegisterRequest(
    string UserName,
    string Email,
    string Password);

public sealed record LoginRequest(
    string UserName,
    string Password);
