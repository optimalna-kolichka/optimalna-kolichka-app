using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Basket.Api.Services;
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
            userId = authenticated
                ? User.FindFirstValue(ClaimTypes.NameIdentifier)
                : null,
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
                "Въведете потребителско име, имейл и парола.");
        }

        if (!new EmailAddressAttribute().IsValid(request.Email))
        {
            return Error(400, "INVALID_EMAIL",
                "Имейлът е невалиден.");
        }

        if (await _userManager.FindByNameAsync(request.UserName) is not null ||
            await _userManager.FindByEmailAsync(request.Email) is not null)
        {
            return Error(400, "USER_ALREADY_EXISTS",
                "Потребителското име или имейлът вече се използва.");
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
                    "Ролята „потребител“ не може да бъде създадена.");
            }
        }

        var addRoleResult = await _userManager.AddToRoleAsync(user, "User");

        if (!addRoleResult.Succeeded)
        {
            await _userManager.DeleteAsync(user);

            return Error(500, "ROLE_ASSIGNMENT_FAILED",
                "Ролята „потребител“ не може да бъде дадена.");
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
                "Грешно потребителско име или парола.");
        }

        var user = await _userManager.FindByNameAsync(request.UserName);

        if (user is null)
        {
            return Error(401, "INVALID_CREDENTIALS",
                "Грешно потребителско име или парола.");
        }

        var result = await _signInManager.PasswordSignInAsync(
            user,
            request.Password,
            isPersistent: false,
            lockoutOnFailure: false);

        if (!result.Succeeded)
        {
            return Error(401, "INVALID_CREDENTIALS",
                "Грешно потребителско име или парола.");
        }

        return NoContent();
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request)
    {
        var user = await _userManager.GetUserAsync(User);

        if (user is null)
        {
            return Error(401, "INVALID_CREDENTIALS",
                "Невалидна сесия. Влезте отново.");
        }

        if (string.IsNullOrEmpty(request.CurrentPassword) ||
            string.IsNullOrEmpty(request.NewPassword))
        {
            return Error(400, "WEAK_PASSWORD",
                "Въведете текущата и новата парола.");
        }

        if (!await _userManager.CheckPasswordAsync(
                user, request.CurrentPassword))
        {
            return Error(400, "WRONG_PASSWORD",
                "Текущата парола е грешна.");
        }

        var result = await _userManager.ChangePasswordAsync(
            user,
            request.CurrentPassword,
            request.NewPassword);

        if (!result.Succeeded)
        {
            return Error(400, "WEAK_PASSWORD",
                string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        var mustChange = (await _userManager.GetClaimsAsync(user))
            .Where(c => c.Type == InitialAdmin.MustChangePasswordClaim)
            .ToList();

        if (mustChange.Count > 0)
        {
            await _userManager.RemoveClaimsAsync(user, mustChange);
        }

        await _signInManager.RefreshSignInAsync(user);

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
                ? "Неуспешен вход"
                : "Заявката е невалидна",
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

public sealed record ChangePasswordRequest(
    string CurrentPassword,
    string NewPassword);