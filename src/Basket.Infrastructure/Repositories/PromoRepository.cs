using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

/// <summary>PriceIntervals, ChainImportDays and PromoAssessments for the promotion check (FR-21 to FR-25).</summary>
public sealed class PromoRepository(AppDbContext db) : IPromoRepository
{
    public async Task<PriceHistorySource?> GetHistorySourceAsync(int chainProductId, int storeId, CancellationToken ct)
    {
        // The store must be of the product's chain.
        var chain = await (
                from p in db.ChainProducts.AsNoTracking()
                join s in db.Stores.AsNoTracking() on p.ChainId equals s.ChainId
                join c in db.Chains.AsNoTracking() on p.ChainId equals c.Id
                where p.Id == chainProductId && s.Id == storeId
                select new { c.Id, c.IsTest })
            .SingleOrDefaultAsync(ct);
        if (chain is null)
            return null;

        var intervals = await db.PriceIntervals.AsNoTracking()
            .Where(i => i.StoreId == storeId && i.ChainProductId == chainProductId)
            .OrderBy(i => i.FromDay)
            .Select(i => new PriceIntervalRow(i.FromDay, i.ToDay, i.Retail, i.Promo))
            .ToListAsync(ct);
        if (intervals.Count == 0)
            return new PriceHistorySource(chain.IsTest, [], []);

        var firstDay = intervals[0].FromDay;
        var importedDays = await db.ChainImportDays.AsNoTracking()
            .Where(d => d.ChainId == chain.Id && d.Day >= firstDay)
            .OrderBy(d => d.Day)
            .Select(d => d.Day)
            .ToListAsync(ct);

        return new PriceHistorySource(chain.IsTest, intervals, importedDays);
    }
}
