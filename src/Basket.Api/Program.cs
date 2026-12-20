
using System.Threading.RateLimiting;
using Basket.Infrastructure;
using Basket.Infrastructure.Data;
using Basket.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Kestrel: HTTP :8080 и HTTPS :8443 със сертификата от mkcert, ако е зададен.
builder.WebHost.ConfigureKestrel(k =>
{
    k.ListenAnyIP(8080);

    var certPath = builder.Configuration["Https:CertPath"];

    if (!string.IsNullOrEmpty(certPath) && File.Exists(certPath))
    {
        k.ListenAnyIP(8443, l =>
            l.UseHttps(certPath, builder.Configuration["Https:CertPassword"]));
    }
});

// CSRF защита.
builder.Services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");

builder.Services.AddControllersWithViews(o =>
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

// ProblemDetails.
builder.Services.AddProblemDetails();

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddScoped<IImportRetryService, ImportRetryService>();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddHostedService<DailyImportWorker>();

// ASP.NET Core Identity.
builder.Services
    .AddIdentity<IdentityUser, IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;

    o.Events.OnRedirectToLogin = ctx =>
    {
        ctx.Response.StatusCode = 401;
        return Task.CompletedTask;
    };

    o.Events.OnRedirectToAccessDenied = ctx =>
    {
        ctx.Response.StatusCode = 403;
        return Task.CompletedTask;
    };
});

builder.Services.AddAuthorization(o =>
    o.AddPolicy("Admin", p => p.RequireRole("Admin")));

// Rate limiting.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    o.AddPolicy("geocode", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1)
            }));

    o.AddPolicy("login", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1)
            }));
});

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
}

app.UseStatusCodePages();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Администратор с генерирана парола трябва първо да я смени.
app.Use(async (ctx, next) =>
{
    if (ctx.User.HasClaim(InitialAdmin.MustChangePasswordClaim, "true")
        && ctx.Request.Path.StartsWithSegments("/api/admin"))
    {
        await Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Сменете генерираната парола, преди да влезете в администрацията.",
            extensions: new Dictionary<string, object?>
            {
                ["errorCode"] = "PASSWORD_CHANGE_REQUIRED"
            })
            .ExecuteAsync(ctx);

        return;
    }

    await next();
});

// Издава CSRF токена за клиента.
app.Use(async (ctx, next) =>
{
    if (HttpMethods.IsGet(ctx.Request.Method))
    {
        var tokens = ctx.RequestServices
            .GetRequiredService<IAntiforgery>()
            .GetAndStoreTokens(ctx);

        ctx.Response.Cookies.Append(
            "XSRF-TOKEN",
            tokens.RequestToken!,
            new CookieOptions
            {
                HttpOnly = false,
                Secure = true,
                SameSite = SameSiteMode.Strict
            });
    }

    await next();
});

app.MapControllers();

// При стартиране: автоматично прилагане на EF Core миграциите.
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
}

// Създаване на ролите и началния администратор.
await using (var scope = app.Services.CreateAsyncScope())
{
    var roleManager =
        scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

    foreach (var roleName in new[] { "User", "Admin" })
    {
        if (!await roleManager.RoleExistsAsync(roleName))
        {
            var result = await roleManager.CreateAsync(
                new IdentityRole(roleName));

            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create role '{roleName}': " +
                    string.Join("; ", result.Errors.Select(e => e.Description)));
            }
        }
    }

    var generatedPassword = await InitialAdmin.EnsureAsync(
        scope.ServiceProvider,
        app.Configuration["Admin:InitialPassword"]);

    if (generatedPassword is not null)
    {
        // Показва се само веднъж: при следващо стартиране администраторът вече съществува.
        app.Logger.LogWarning(
            "Създаден е администратор „{UserName}“ с парола {Password}. Сменете я при първия вход (POST /api/auth/change-password).",
            InitialAdmin.UserName,
            generatedPassword);
    }
}

// Seed на тестовата верига.
if (app.Configuration.GetValue<bool>("TestData:SeedTestChain"))
{
    await using var scope = app.Services.CreateAsyncScope();

    await scope.ServiceProvider
        .GetRequiredService<Basket.Infrastructure.TestData.TestChainSeeder>()
        .SeedAsync(CancellationToken.None);
}

app.Run();

public partial class Program;
