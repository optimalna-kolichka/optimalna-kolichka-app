using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Promotions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Търсене на продукт (FR-07) и история на цената (FR-25). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Route("api/products")]
public class ProductsController(IProductRepository products) : ControllerBase
{
    // ?q&category&lat?&lon?&radiusKm? → [ { productId (CanonicalId), name, unit, offers: [...] } ]; 400 празно q и без категория
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string? q, [FromQuery] short? category,
                                [FromQuery] double? lat, [FromQuery] double? lon, [FromQuery] double? radiusKm,
                                CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q) && category is null)
            return Invalid("EMPTY_SEARCH", "Въведете наименование или изберете група.");

        GeoPoint? origin = null;
        if (lat is not null || lon is not null)
        {
            if (lat is not (>= -90 and <= 90) || lon is not (>= -180 and <= 180))
                return Invalid("INVALID_LOCATION", "Невалидни координати.");
            origin = new GeoPoint(lat.Value, lon.Value);
        }
        if (radiusKm is not (null or (>= 0.5 and <= 20)))
            return Invalid("INVALID_RADIUS", "Радиусът трябва да е от 0,5 до 20 км.");

        return Ok(await products.SearchAsync(
            new ProductQuery(q, category, origin, radiusKm ?? OptimizationDefaults.RadiusKm), ct));
    }

    private ObjectResult Invalid(string errorCode, string title)
        => Problem(title: title, statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["errorCode"] = errorCode });

    // {id} = ChainProductId; ?storeId&days (60, от 7 до 120)
    // → { points, promoStart, p30, delta, h, promoClass, inflatedPeriods, anomalies, isTestData }; 404
    [HttpGet("/api/chain-products/{id:int}/history")]
    public async Task<IActionResult> History(int id, [FromQuery] int? storeId, [FromServices] IPromoRepository promos,
        [FromServices] IPromoAnalyzer analyzer, CancellationToken ct, [FromQuery] int days = PriceHistoryReport.DefaultDays)
    {
        if (storeId is null)
            return Invalid("INVALID_STORE", "Изберете обект.");
        if (days is < PriceHistoryReport.MinDays or > PriceHistoryReport.MaxDays)
            return Invalid("INVALID_DAYS", "Периодът трябва да е от 7 до 120 дни.");

        var source = await promos.GetHistorySourceAsync(id, storeId.Value, ct);
        if (source is null)
            return ApiProblems.Create(StatusCodes.Status404NotFound, "PRODUCT_NOT_FOUND",
                "Продуктът или обектът не съществува.");

        return Ok(PriceHistoryReport.Build(source, days, analyzer));
    }
}
