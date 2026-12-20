using Basket.Api.Services;
using Microsoft.Extensions.Hosting;
using Basket.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Basket.Tests.Auth;

public sealed class AuthTestFactory(string connectionString, string? adminPassword = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        if (adminPassword is not null)
            builder.UseSetting("Admin:InitialPassword", adminPassword);

        builder.ConfigureServices(services =>
        {
            var worker = services.SingleOrDefault(
    descriptor =>
        descriptor.ServiceType == typeof(IHostedService) &&
        descriptor.ImplementationType == typeof(DailyImportWorker));

            if (worker is not null)
            {
                services.Remove(worker);
            }
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<AppDbContext>();

            services.AddDbContext<AppDbContext>(options =>
                options.UseNpgsql(connectionString));
        });
    }
}
