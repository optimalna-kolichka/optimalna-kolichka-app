using Basket.Domain.Geo;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

/// <summary>Заявката зад GET /api/products (FR-07).</summary>
internal static class ProductSearch
{
    /// <summary>Договорът не дава граница за броя продукти, а „мляко“ връща хиляди; остават тези в най-много вериги.</summary>
    private const int MaxProducts = 50;

    /// <summary>„Без координати: 50-те най-евтини оферти на продукт“ (Таблица 4).</summary>
    private const int MaxOffersWithoutOrigin = 50;

    private sealed record Row(
        int ProductId, string Name, string Unit, int ChainProductId, int StoreId, string Chain, double? Lat, double? Lon,
        decimal Price, decimal? PromoPrice, decimal? Qty, short? PromoClass, bool IsTestData);

    public static async Task<IReadOnlyList<ProductSearchResult>> SearchAsync(
        AppDbContext db, ProductQuery query, CancellationToken ct)
    {
        // Всяка дума поотделно: веригите пишат думите в различен ред („МЛЯКО ВЕРЕЯ“, „Верея мляко“).
        var patterns = (query.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => $"%{word.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%")
            .ToArray();
        var category = query.Category;
        var stores = query.Origin is null ? null : await StoresInRadiusAsync(db, query.Origin, query.RadiusKm, ct);
        var maxOffers = query.Origin is null ? MaxOffersWithoutOrigin : int.MaxValue;

        var rows = await db.Database.SqlQuery<Row>($"""
            WITH matched AS (
                SELECT DISTINCT "CanonicalId"
                FROM "ChainProducts"
                WHERE "CanonicalId" IS NOT NULL
                  AND "Name" ILIKE ALL ({patterns})
                  AND ({category}::smallint IS NULL OR "Category" = {category})
            ),
            offers AS (
                SELECT p."CanonicalId", p."Id" AS "ChainProductId", p."Qty", p."ChainId",
                       i."StoreId", i."FromDay", i."Retail", i."Promo",
                       ROW_NUMBER() OVER (PARTITION BY p."CanonicalId"
                           ORDER BY COALESCE(i."Promo", i."Retail"), i."StoreId", p."Id") AS rank
                FROM matched m
                JOIN "ChainProducts" p ON p."CanonicalId" = m."CanonicalId"
                JOIN "PriceIntervals" i ON i."ChainProductId" = p."Id" AND i."ToDay" IS NULL
                WHERE {stores}::int[] IS NULL OR i."StoreId" = ANY ({stores})
            ),
            top AS (
                SELECT "CanonicalId", COUNT(DISTINCT "ChainId") AS chains
                FROM offers
                GROUP BY "CanonicalId"
                ORDER BY chains DESC, "CanonicalId"
                LIMIT {MaxProducts}
            )
            SELECT g."Id" AS "ProductId", g."DisplayName" AS "Name", g."Unit"::text AS "Unit",
                   o."ChainProductId", o."StoreId", regexp_replace(c."Name", '_[0-9]+$', '') AS "Chain",
                   s."Lat", s."Lon", o."Retail" AS "Price", o."Promo" AS "PromoPrice", o."Qty",
                   a."Class" AS "PromoClass", c."IsTest" AS "IsTestData"
            FROM top t
            JOIN offers o ON o."CanonicalId" = t."CanonicalId" AND o.rank <= {maxOffers}
            JOIN "CanonicalProducts" g ON g."Id" = t."CanonicalId"
            JOIN "Stores" s ON s."Id" = o."StoreId"
            JOIN "Chains" c ON c."Id" = s."ChainId"
            LEFT JOIN LATERAL (
                SELECT x."Class"
                FROM "PromoAssessments" x
                WHERE o."Promo" IS NOT NULL AND x."StoreId" = o."StoreId"
                  AND x."ChainProductId" = o."ChainProductId" AND x."Day" >= o."FromDay"
                ORDER BY x."Day" DESC
                LIMIT 1
            ) a ON TRUE
            ORDER BY t.chains DESC, t."CanonicalId", o.rank
            """).ToListAsync(ct);

        return rows.GroupBy(r => (r.ProductId, r.Name, r.Unit))
            .Select(g => new ProductSearchResult(g.Key.ProductId, g.Key.Name, g.Key.Unit.TrimEnd(), g.Select(ToOffer).ToList()))
            .ToList();
    }

    private static ProductOffer ToOffer(Row r) => new(
        r.ChainProductId, r.StoreId, r.Chain, r.Lat, r.Lon, r.Price, r.PromoPrice,
        (r.PromoPrice ?? r.Price) / r.Qty,
        r.PromoClass is { } promoClass ? ((PromoClass)promoClass).ToString() : null,
        r.IsTestData);

    // Не през IStoreLocator: той пропуска тестовите вериги, а търсенето ги показва, обозначени.
    private static async Task<int[]> StoresInRadiusAsync(
        AppDbContext db, GeoPoint origin, double radiusKm, CancellationToken ct)
    {
        var stores = await db.Stores
            .Where(s => s.GeoStatus == GeoStatus.Found && s.Lat != null && s.Lon != null)
            .Select(s => new { s.Id, Lat = s.Lat!.Value, Lon = s.Lon!.Value })
            .ToListAsync(ct);
        return stores.Where(s => GeoDistance.RoadKm(origin, new GeoPoint(s.Lat, s.Lon)) <= radiusKm)
            .Select(s => s.Id).ToArray();
    }
}
