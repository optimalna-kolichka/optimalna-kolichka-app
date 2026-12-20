using System.Runtime.CompilerServices;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Snapshot;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

/// <summary>PriceIntervals и свързаните таблици през EF Core (т. 4.2.1); тук само четенето за снимката на цените.</summary>
public sealed class PriceRepository(AppDbContext db) : IPriceRepository
{
    public Task<DateOnly?> GetLastImportedDayAsync(CancellationToken ct)
        => (from d in db.ChainImportDays.AsNoTracking()
            join c in db.Chains.AsNoTracking() on d.ChainId equals c.Id
            where !c.IsTest // the test chain is not in the snapshot (5.1)
            select (DateOnly?)d.Day).MaxAsync(ct);

    public async Task<ImportStamp> GetImportStampAsync(CancellationToken ct)
    {
        var days = db.ChainImportDays.AsNoTracking();
        return new ImportStamp(
            await days.MaxAsync(d => (DateOnly?)d.Day, ct),
            await days.CountAsync(ct),
            await days.SumAsync(d => (long)d.Rows, ct));
    }

    public async Task<IReadOnlyList<SnapshotProduct>> GetSnapshotProductsAsync(CancellationToken ct)
    {
        var rows = await (
                from p in db.ChainProducts.AsNoTracking()
                join c in db.Chains.AsNoTracking() on p.ChainId equals c.Id
                where !c.IsTest
                join g in db.CanonicalProducts.AsNoTracking() on p.CanonicalId equals g.Id into groups
                from g in groups.DefaultIfEmpty()
                orderby p.Id
                select new { p.Id, p.Name, p.CanonicalId, CanonicalUnit = g == null ? null : g.Unit, p.Qty, p.Unit })
            .ToListAsync(ct);

        return rows
            .Select(r => new SnapshotProduct(r.Id, r.CanonicalId, ParseUnit(r.CanonicalUnit), r.Qty, ParseUnit(r.Unit), r.Name))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<int, string>> GetCanonicalNamesAsync(CancellationToken ct)
        => await db.CanonicalProducts.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.DisplayName, ct);

    public async IAsyncEnumerable<SnapshotPrice> StreamCurrentPricesAsync([EnumeratorCancellation] CancellationToken ct)
    {
        // Оценката на промоцията е от последния внесен ден на веригата, т.е. за текущата цена.
        var rows = db.Database.SqlQuery<CurrentPriceRow>($"""
            WITH last_days AS (
                SELECT "ChainId", max("Day") AS "Day"
                FROM "ChainImportDays"
                GROUP BY "ChainId"
            )
            SELECT p."StoreId",
                   p."ChainProductId",
                   COALESCE(p."Promo", p."Retail") AS "Price",
                   CASE WHEN p."Promo" IS NULL THEN NULL ELSE a."Class" END AS "PromoClass"
            FROM "PriceIntervals" p
            JOIN "Stores" s ON s."Id" = p."StoreId"
            JOIN "Chains" c ON c."Id" = s."ChainId" AND NOT c."IsTest"
            LEFT JOIN last_days d ON d."ChainId" = c."Id"
            LEFT JOIN "PromoAssessments" a
                   ON a."StoreId" = p."StoreId"
                  AND a."ChainProductId" = p."ChainProductId"
                  AND a."Day" = d."Day"
            WHERE p."ToDay" IS NULL
            """);

        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(ct))
            yield return new SnapshotPrice(row.StoreId, row.ChainProductId, row.Price, (PromoClass?)row.PromoClass);
    }

    // char(2) допълва „л“ с интервал.
    private static UnitOfMeasure? ParseUnit(string? text) => text?.TrimEnd() switch
    {
        null => null,
        "кг" => UnitOfMeasure.Kg,
        "л" => UnitOfMeasure.L,
        "бр" => UnitOfMeasure.Pc,
        "оп" => UnitOfMeasure.Pack,
        _ => null,   // непозната единица: продуктът остава без разпознато количество
    };

    private sealed class CurrentPriceRow
    {
        public int StoreId { get; init; }
        public int ChainProductId { get; init; }
        public decimal Price { get; init; }
        public short? PromoClass { get; init; }
    }
}
