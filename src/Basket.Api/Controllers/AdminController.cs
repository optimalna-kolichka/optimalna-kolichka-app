using Basket.Domain.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Административни функции (FR-27). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Authorize(Policy = "Admin")]
[Route("api/admin")]
public class AdminController : ControllerBase
{
    [HttpGet("imports")] public IActionResult Imports([FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        => StatusCode(StatusCodes.Status501NotImplemented);
    [HttpGet("match-reviews")] public IActionResult MatchReviews([FromQuery] MatchReviewStatus? status)
        => StatusCode(StatusCodes.Status501NotImplemented);
    // 409 обединяването е невъзможно (с причината)
    [HttpPost("match-reviews/{id:int}")] public IActionResult Decide(int id, [FromBody] object body)
        => StatusCode(StatusCodes.Status501NotImplemented);
    [HttpGet("stores")] public IActionResult Stores([FromQuery] GeoStatus? geoStatus)
        => StatusCode(StatusCodes.Status501NotImplemented);
    [HttpPut("settings/fuel-price")] public IActionResult FuelPrice([FromBody] object body)
        => StatusCode(StatusCodes.Status501NotImplemented);
}
