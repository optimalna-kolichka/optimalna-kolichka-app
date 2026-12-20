using System.Text.Json;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

if (args.Length != 1 || !DateOnly.TryParse(args[0], out var day))
{
    Console.WriteLine("Usage: ImportRunner yyyy-MM-dd");
    return;
}

var connectionString = Environment.GetEnvironmentVariable("DB_CONNECTION")
    ?? throw new InvalidOperationException("DB_CONNECTION is missing.");

var config = new ConfigurationManager();
config["ConnectionStrings:Db"] = connectionString;
config["Kzp:BaseUrl"] = "https://kolkostruva.bg/opendata_files/";

var services = new ServiceCollection();

services.AddSingleton<IConfiguration>(config);
services.AddInfrastructure(config);

await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();

var importer = scope.ServiceProvider.GetRequiredService<IPriceImporter>();

Console.WriteLine($"Starting KZP import for {day:yyyy-MM-dd}...");

var result = await importer.ImportDayAsync(day, CancellationToken.None);

Console.WriteLine(JsonSerializer.Serialize(
    result,
    new JsonSerializerOptions { WriteIndented = true }));

// Promotions of the imported day are assessed as after the daily import (FR-21 to FR-23).
if (result.Status is ImportStatus.Success or ImportStatus.Incomplete)
{
    var assessed = await scope.ServiceProvider.GetRequiredService<IPromoAnalyzer>()
        .AssessDayAsync(day, CancellationToken.None);
    Console.WriteLine($"Assessed {assessed} promotions for {day:yyyy-MM-dd}.");
}
