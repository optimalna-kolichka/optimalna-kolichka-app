
using System.Globalization;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Basket.Api.Controllers;

[ApiController]
[Route("api/status")]
public class StatusController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        // Test chains are not real prices and do not count for freshness (5.1).
        var realDays = from d in db.ChainImportDays
                       join c in db.Chains on d.ChainId equals c.Id
                       where !c.IsTest
                       select d;

        var pricesDate = await realDays
            .MaxAsync(x => (DateOnly?)x.Day, ct);

        var lastImportStatus = await db.ImportRuns
            .OrderByDescending(x => x.Day)
            .Select(x => (ImportStatus?)x.Status)
            .FirstOrDefaultAsync(ct);

        var staleChains = 0;

        if (pricesDate.HasValue)
        {
            staleChains = await realDays
                .GroupBy(x => x.ChainId)
                .Select(g => g.Max(x => x.Day))
                .CountAsync(day => day < pricesDate.Value, ct);
        }

        var sofiaTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Sofia");
        var sofiaNow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, sofiaTimeZone);
        var yesterday = DateOnly.FromDateTime(sofiaNow.DateTime).AddDays(-1);
        return Ok(new
        {
            pricesDate,
            isStale = !pricesDate.HasValue || pricesDate.Value < yesterday,
            lastImportStatus = lastImportStatus?.ToString(),
            staleChains
        });
    }

    [HttpGet("/api/settings/defaults")]
    public async Task<IActionResult> Defaults(CancellationToken ct)
    {
        var fuelPriceValue = await db.AppSettings
            .AsNoTracking()
            .Where(x => x.Key == "FuelPriceEur")
            .Select(x => x.Value)
            .FirstOrDefaultAsync(ct);

        var fuelPrice = decimal.TryParse(
            fuelPriceValue,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var parsedPrice)
                ? parsedPrice
                : OptimizationDefaults.FuelPriceEur;

        return Ok(new
        {
            radiusKm = OptimizationDefaults.RadiusKm,
            k = OptimizationDefaults.K,
            mode = OptimizationDefaults.Mode.ToString(),
            consumptionL100 = OptimizationDefaults.ConsumptionL100,
            fuelPriceEur = fuelPrice,
            maxTourKm = OptimizationDefaults.MaxTourKm
        });
    }
}
