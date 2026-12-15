
using System.Net;
using System.Net.Http.Json;
using Basket.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Auth;

public sealed class AuthControllerTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _database =
        new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("basket_auth_tests")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();

    private AuthTestFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _database.StartAsync();

        _factory = new AuthTestFactory(_database.GetConnectionString());

        _client = _factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                HandleCookies = true
            });
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        _factory?.Dispose();
        await _database.DisposeAsync();
    }


    private async Task<string> GetCsrfTokenAsync()
    {
        var response = await _client.GetAsync("/__csrf-token-probe");

        Assert.True(
            response.Headers.TryGetValues("Set-Cookie", out var cookies),
            $"CSRF cookies were not returned. HTTP status: {response.StatusCode}");

        var csrfCookie = cookies!
            .FirstOrDefault(c => c.StartsWith("XSRF-TOKEN="));

        Assert.NotNull(csrfCookie);

        return csrfCookie!
            .Split(';')[0]
            ["XSRF-TOKEN=".Length..];
    }


    [Fact]
    public async Task Startup_CreatesUserAndAdminRoles()
    {
        using var scope = _factory.Services.CreateScope();

        var roleManager =
            scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        Assert.True(await roleManager.RoleExistsAsync("User"));
        Assert.True(await roleManager.RoleExistsAsync("Admin"));
    }

    [Fact]
    public async Task Register_WithoutCsrfToken_Returns400()
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/auth/register");

        request.Content = JsonContent.Create(new
        {
            userName = "csrfuser",
            email = "csrf@example.com",
            password = "StrongPassword123!"
        });

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<HttpResponseMessage> PostWithCsrfAsync(
        string url,
        object? body = null)
    {
        var token = await GetCsrfTokenAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, url);

        request.Headers.Add("X-CSRF-TOKEN", token);

        if (body is not null)
            request.Content = JsonContent.Create(body);

        return await _client.SendAsync(request);
    }

    [Fact]
    public async Task Register_ValidUser_Returns204AndCreatesUserRole()
    {
        var response = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "testuser",
                email = "test@example.com",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        Assert.Contains(
            response.Headers.GetValues("Set-Cookie"),
            cookie => cookie.Contains(".AspNetCore.Identity.Application"));

        using var scope = _factory.Services.CreateScope();

        var userManager =
            scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();

        var user = await userManager.FindByNameAsync("testuser");

        Assert.NotNull(user);

        var roles = await userManager.GetRolesAsync(user!);

        Assert.Contains("User", roles);
    }

    [Fact]
    public async Task Register_DuplicateUsername_Returns400()
    {
        var first = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "duplicateuser",
                email = "first@example.com",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var second = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "duplicateuser",
                email = "second@example.com",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task Register_DuplicateEmail_Returns400()
    {
        var first = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "firstuser",
                email = "same@example.com",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var second = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "seconduser",
                email = "same@example.com",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task Register_WeakPassword_Returns400()
    {
        var response = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "weakuser",
                email = "weak@example.com",
                password = "weak"
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();

        Assert.Contains("WEAK_PASSWORD", content);
    }

    [Fact]
    public async Task Login_ValidCredentials_Returns204()
    {
        var registration = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "loginuser",
                email = "login@example.com",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.NoContent, registration.StatusCode);

        await PostWithCsrfAsync("/api/auth/logout");

        var response = await PostWithCsrfAsync(
            "/api/auth/login",
            new
            {
                userName = "loginuser",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Login_InvalidCredentials_Returns401()
    {
        var response = await PostWithCsrfAsync(
            "/api/auth/login",
            new
            {
                userName = "unknownuser",
                password = "WrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_Returns204AndExpiresAuthenticationCookie()
    {
        var registration = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "logoutuser",
                email = "logout@example.com",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.NoContent, registration.StatusCode);

        var response = await PostWithCsrfAsync("/api/auth/logout");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        Assert.True(
            response.Headers.TryGetValues("Set-Cookie", out var cookies),
            "Logout did not return a cookie-clearing header.");

        Assert.Contains(
            cookies!,
            cookie =>
                cookie.Contains(".AspNetCore.Identity.Application") &&
                cookie.Contains("expires=", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Logout_Returns204()
    {
        var registration = await PostWithCsrfAsync(
            "/api/auth/register",
            new
            {
                userName = "logoutuser",
                email = "logout@example.com",
                password = "StrongPassword123!"
            });

        Assert.Equal(HttpStatusCode.NoContent, registration.StatusCode);

        var response = await PostWithCsrfAsync("/api/auth/logout");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Login_MoreThanFiveAttempts_Returns429()
    {
        var token = await GetCsrfTokenAsync();

        var responses = new List<HttpResponseMessage>();

        try
        {
            for (var i = 0; i < 6; i++)
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Post,
                    "/api/auth/login");

                request.Headers.Add("X-CSRF-TOKEN", token);
                request.Content = JsonContent.Create(new
                {
                    userName = "ratelimituser",
                    password = "WrongPassword123!"
                });

                responses.Add(await _client.SendAsync(request));
            }

            Assert.Equal(
                HttpStatusCode.TooManyRequests,
                responses[5].StatusCode);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }
    }
}
