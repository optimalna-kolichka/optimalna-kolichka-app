using System.Security.Claims;
using Basket.Domain.Interfaces;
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
    /// <summary>Опашката се решава отгоре надолу: решените двойки излизат и идват следващите.</summary>
    private const int MaxReviews = 200;

    [HttpGet("match-reviews")]
    public async Task<IActionResult> MatchReviews(
        [FromQuery] MatchReviewStatus? status, [FromServices] IMatchReviewRepository reviews, CancellationToken ct)
        => Ok(await reviews.GetQueueAsync(status, MaxReviews, ct));

    // { confirm } → { status }; 409 обединяването е невъзможно (с причината)
    [HttpPost("match-reviews/{id:int}")]
    public async Task<IActionResult> Decide(
        int id, [FromBody] ReviewDecisionRequest request, [FromServices] IProductMatcher matcher, CancellationToken ct)
    {
        if (request.Confirm is not { } confirm)
            return Error(StatusCodes.Status400BadRequest, "INVALID_DECISION", "Липсва решение за двойката.");
        try
        {
            var result = await matcher.DecideReviewAsync(
                id, confirm, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct);
            return result.Applied
                ? Ok(new { status = result.Status.ToString() })
                : Error(StatusCodes.Status409Conflict, "MERGE_CONFLICT", result.ConflictReason!);
        }
        catch (KeyNotFoundException)
        {
            return Error(StatusCodes.Status404NotFound, "REVIEW_NOT_FOUND", "Няма такава двойка.");
        }
    }

    private ObjectResult Error(int status, string errorCode, string title)
        => Problem(title: title, statusCode: status,
            extensions: new Dictionary<string, object?> { ["errorCode"] = errorCode });

    [HttpGet("stores")] public IActionResult Stores([FromQuery] GeoStatus? geoStatus)
        => StatusCode(StatusCodes.Status501NotImplemented);
    [HttpPut("settings/fuel-price")] public IActionResult FuelPrice([FromBody] object body)
        => StatusCode(StatusCodes.Status501NotImplemented);
}

public sealed record ReviewDecisionRequest(bool? Confirm);
