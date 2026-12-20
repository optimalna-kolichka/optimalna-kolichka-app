using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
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

    public async Task<IReadOnlyList<PromoCandidate>> GetPromoCandidatesAsync(DateOnly day, CancellationToken ct)
    {
        // One query: the products in promotion on the day (only if their chain was imported that day)
        // together with all their intervals up to the day (architecture 4.1.4).
        var rows = await db.Database.SqlQuery<CandidateIntervalRow>($"""
            WITH promo AS (
                SELECT p."StoreId", p."ChainProductId", s."ChainId", p."Promo" AS "CurrentPromo"
                FROM "PriceIntervals" p
                JOIN "Stores" s ON s."Id" = p."StoreId"
                JOIN "ChainImportDays" d ON d."ChainId" = s."ChainId" AND d."Day" = {day}
                WHERE p."Promo" IS NOT NULL
                  AND p."FromDay" <= {day}
                  AND (p."ToDay" IS NULL OR p."ToDay" >= {day})
            )
            SELECT promo."StoreId", promo."ChainProductId", promo."ChainId", promo."CurrentPromo",
                   i."FromDay", i."ToDay", i."Retail", i."Promo"
            FROM promo
            JOIN "PriceIntervals" i
              ON i."StoreId" = promo."StoreId" AND i."ChainProductId" = promo."ChainProductId"
            WHERE i."FromDay" <= {day}
            """).ToListAsync(ct);
        if (rows.Count == 0)
            return [];

        var chainIds = rows.Select(r => r.ChainId).Distinct().ToList();
        var firstDay = rows.Min(r => r.FromDay);
        var importDays = (await db.ChainImportDays.AsNoTracking()
                .Where(d => chainIds.Contains(d.ChainId) && d.Day >= firstDay && d.Day <= day)
                .Select(d => new { d.ChainId, d.Day })
                .ToListAsync(ct))
            .GroupBy(d => d.ChainId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<DateOnly>)g.Select(d => d.Day).Order().ToList());

        // IsTestData does not matter for the assessment; test chains are assessed like the others.
        return rows
            .GroupBy(r => (r.StoreId, r.ChainProductId))
            .Select(g =>
            {
                var first = g.First();
                var intervals = g.OrderBy(r => r.FromDay)
                    .Select(r => new PriceIntervalRow(r.FromDay, r.ToDay, r.Retail, r.Promo))
                    .ToList();
                return new PromoCandidate(first.StoreId, first.ChainProductId, first.CurrentPromo,
                    new PriceHistorySource(false, intervals, importDays.GetValueOrDefault(first.ChainId, [])));
            })
            .ToList();
    }

    public async Task SaveAssessmentsAsync(DateOnly day, IReadOnlyList<StoredPromoAssessment> assessments, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.PromoAssessments.Where(a => a.Day == day).ExecuteDeleteAsync(ct);
        db.PromoAssessments.AddRange(assessments.Select(s => new PromoAssessmentEntity
        {
            StoreId = s.StoreId,
            ChainProductId = s.ChainProductId,
            Day = day,
            Current = s.Assessment.Current,
            P30 = s.Assessment.P30,
            Delta = s.Assessment.Delta,
            H = s.Assessment.H,
            Class = s.Assessment.Class,
            Z = s.Assessment.Z,
        }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
    }

    private sealed class CandidateIntervalRow
    {
        public int StoreId { get; init; }
        public int ChainProductId { get; init; }
        public int ChainId { get; init; }
        public decimal CurrentPromo { get; init; }
        public DateOnly FromDay { get; init; }
        public DateOnly? ToDay { get; init; }
        public decimal Retail { get; init; }
        public decimal? Promo { get; init; }
    }
}
