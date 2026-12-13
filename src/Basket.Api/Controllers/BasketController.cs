using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Оптимизация на кошницата (FR-14 до FR-20). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Authorize]
[Route("api/basket")]
public class BasketController : ControllerBase
{
    // POST optimize → 200 { candidates, stores, lines, basketPrice, tourKm, fuelCost, totalCost, bestSingleStore?, savings?, pricesDate }
    // 400 невалидни параметри; 404 чужд или несъществуващ списък;
    // 422 { errorCode: PRODUCT_UNAVAILABLE | STORE_LIMIT_EXCEEDED | TOUR_LIMIT_EXCEEDED, ... }
    [HttpPost("optimize")]
    public IActionResult Optimize([FromBody] object request)
        => StatusCode(StatusCodes.Status501NotImplemented);
}
