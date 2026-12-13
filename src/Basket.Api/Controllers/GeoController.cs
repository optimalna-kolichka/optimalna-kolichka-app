using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Геокодиране на адреса на потребителя (FR-06). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Route("api/geocode")]
public class GeoController : ControllerBase
{
    // ?q= → { lat, lon, displayName }; 404 ненамерен; 429; 503 недостъпен Nominatim
    [HttpGet]
    [EnableRateLimiting("geocode")]
    public IActionResult Geocode([FromQuery] string q)
        => StatusCode(StatusCodes.Status501NotImplemented);
}
