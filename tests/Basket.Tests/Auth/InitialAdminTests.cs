using System.Net;
using System.Net.Http.Json;
using Basket.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Auth;

/// <summary>Първият администратор от Admin__InitialPassword (FR-26, т. 6, Таблица 7).</summary>
public sealed class InitialAdminTests : IAsyncLifetime
{
    private const string ConfiguredPassword = "Configured-Admin-1";

    private readonly PostgreSqlContainer _database =
        new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("basket_admin_tests")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();

    private AuthTestFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _database.StartAsync();
        _factory = new AuthTestFactory(_database.GetConnectionString(), ConfiguredPassword);
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true,
        });
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Startup_creates_admin_with_configured_password()
    {
        var login = await PostAsync("/api/auth/login", new { userName = InitialAdmin.UserName, password = ConfiguredPassword });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);

        var imports = await _client.GetAsync("/api/admin/imports");
        Assert.Equal(HttpStatusCode.OK, imports.StatusCode);
    }

    [Fact]
    public async Task Existing_admin_is_kept_on_next_start()
    {
        using var scope = _factory.Services.CreateScope();

        var generated = await InitialAdmin.EnsureAsync(scope.ServiceProvider, "Other-Password-2");

        Assert.Null(generated);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var admins = await users.GetUsersInRoleAsync("Admin");
        Assert.True(await users.CheckPasswordAsync(Assert.Single(admins), ConfiguredPassword));
    }

    [Fact]
    public async Task Generated_password_must_be_changed_before_admin_pages()
    {
        string password;
        using (var scope = _factory.Services.CreateScope())
        {
            await DeleteAdminAsync(scope.ServiceProvider);
            password = Assert.IsType<string>(await InitialAdmin.EnsureAsync(scope.ServiceProvider, ""));
        }

        var login = await PostAsync("/api/auth/login", new { userName = InitialAdmin.UserName, password });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);

        var blocked = await _client.GetAsync("/api/admin/imports");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Contains("PASSWORD_CHANGE_REQUIRED", await blocked.Content.ReadAsStringAsync());

        var change = await PostAsync("/api/auth/change-password",
            new { currentPassword = password, newPassword = "Changed-Admin-3" });
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);

        var allowed = await _client.GetAsync("/api/admin/imports");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task Change_password_with_wrong_current_password_returns_400()
    {
        await PostAsync("/api/auth/login", new { userName = InitialAdmin.UserName, password = ConfiguredPassword });

        var change = await PostAsync("/api/auth/change-password",
            new { currentPassword = "Wrong-Password-9", newPassword = "Changed-Admin-3" });

        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
        Assert.Contains("WRONG_PASSWORD", await change.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Change_password_without_login_returns_401()
    {
        var change = await PostAsync("/api/auth/change-password",
            new { currentPassword = ConfiguredPassword, newPassword = "Changed-Admin-3" });

        Assert.Equal(HttpStatusCode.Unauthorized, change.StatusCode);
    }

    [Fact]
    public async Task Regular_user_named_admin_is_never_promoted()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        await DeleteAdminAsync(scope.ServiceProvider);
        var impostor = new IdentityUser { UserName = InitialAdmin.UserName, Email = "x@example.com" };
        Assert.True((await users.CreateAsync(impostor, "Impostor-Pass-4")).Succeeded);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => InitialAdmin.EnsureAsync(scope.ServiceProvider, ConfiguredPassword));

        Assert.False(await users.IsInRoleAsync(impostor, "Admin"));
    }

    private static async Task DeleteAdminAsync(IServiceProvider services)
    {
        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        foreach (var admin in await users.GetUsersInRoleAsync("Admin"))
            await users.DeleteAsync(admin);
    }

    private async Task<HttpResponseMessage> PostAsync(string url, object body)
    {
        // Всеки GET издава бисквитката XSRF-TOKEN.
        var probe = await _client.GetAsync("/__csrf-token-probe");
        var token = probe.Headers.GetValues("Set-Cookie")
            .First(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal))
            .Split(';')[0]["XSRF-TOKEN=".Length..];

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("X-CSRF-TOKEN", Uri.UnescapeDataString(token));
        request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }
}
