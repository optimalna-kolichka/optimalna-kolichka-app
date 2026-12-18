using System.Globalization;
using Basket.Domain.Interfaces;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

/// <summary>AppSettings през EF Core (т. 4.2.1).</summary>
public sealed class SettingsRepository(AppDbContext db) : ISettingsRepository
{
    /// <summary>Ключът, който ползва и GET /api/settings/defaults.</summary>
    public const string FuelPriceKey = "FuelPriceEur";

    public async Task<decimal?> GetFuelPriceAsync(CancellationToken ct)
    {
        var value = await db.AppSettings.AsNoTracking()
            .Where(s => s.Key == FuelPriceKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);

        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var price) && price > 0
            ? price
            : null;
    }
}
