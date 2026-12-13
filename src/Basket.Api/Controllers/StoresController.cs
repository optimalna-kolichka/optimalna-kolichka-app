using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Обектите в радиус (FR-05, FR-06). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Route("api/stores")]
public class StoresController : ControllerBase
{
    // ?lat&lon&radiusKm → [ { id, chain, address, lat, lon } ]; 400 при радиус извън [0,5; 20]
    [HttpGet]
    public IActionResult Get([FromQuery] double lat, [FromQuery] double lon, [FromQuery] double radiusKm)
        => StatusCode(StatusCodes.Status501NotImplemented);
}
