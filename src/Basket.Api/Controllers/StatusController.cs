using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Състояние на цените (FR-03) и стойностите по подразбиране (FR-14). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Route("api/status")]
public class StatusController : ControllerBase
{
    // { pricesDate, isStale, lastImportStatus, staleChains }
    [HttpGet]
    public IActionResult Get()
        => StatusCode(StatusCodes.Status501NotImplemented);

    // { radiusKm, k, mode, consumptionL100, fuelPriceEur, maxTourKm } (FR-06, FR-14, OptimizationDefaults)
    [HttpGet("/api/settings/defaults")]
    public IActionResult Defaults()
        => StatusCode(StatusCodes.Status501NotImplemented);
}
