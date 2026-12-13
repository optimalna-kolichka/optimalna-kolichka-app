using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Търсене на продукт (FR-07) и история на цената (FR-25). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Route("api/products")]
public class ProductsController : ControllerBase
{
    // ?q&category&lat?&lon?&radiusKm? → [ { productId (CanonicalId), name, unit, offers: [...] } ]; 400 празно q и без категория
    [HttpGet]
    public IActionResult Search([FromQuery] string? q, [FromQuery] short? category,
                                [FromQuery] double? lat, [FromQuery] double? lon, [FromQuery] double? radiusKm)
        => StatusCode(StatusCodes.Status501NotImplemented);

    // {id} = ChainProductId; ?storeId&days (60, от 7 до 120)
    // → { points, promoStart, p30, delta, h, promoClass, inflatedPeriods, anomalies, isTestData }; 404
    [HttpGet("/api/chain-products/{id:int}/history")]
    public IActionResult History(int id, [FromQuery] int storeId, [FromQuery] int days = 60)
        => StatusCode(StatusCodes.Status501NotImplemented);
}
