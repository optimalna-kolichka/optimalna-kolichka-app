using Basket.Api.Services;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Basket.Api.Controllers;

/// <summary>Administrative functions (FR-27).</summary>
[ApiController]
[Authorize(Policy = "Admin")]
[Route("api/admin")]
public class AdminController : ControllerBase
{
    private const int MaxReviews = 200;
    private const string FuelPriceKey = "FuelPriceEur";

    [HttpGet("imports")]
    public async Task<IActionResult> Imports(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromServices] AppDbContext db,
        CancellationToken ct)
    {
        if (from.HasValue && to.HasValue && from.Value > to.Value)
        {
            return Error(
                StatusCodes.Status400BadRequest,
                "INVALID_DATE_RANGE",
                "'from' cannot be later than 'to'.");
        }

        var query = db.ImportRuns.AsNoTracking().AsQueryable();

        if (from.HasValue)
            query = query.Where(x => x.Day >= from.Value);

        if (to.HasValue)
            query = query.Where(x => x.Day <= to.Value);

        var imports = await query
            .OrderByDescending(x => x.Day)
            .Select(x => new
            {
                x.Day,
                x.Status,
                x.Attempts,
                x.Chains,
                x.Stores,
                x.Rows,
                x.Rejected,
                x.StoresNoGeo,
                x.Error,
                x.NextAttemptAt
            })
            .ToListAsync(ct);

        var result = imports.Select(x => new
        {
            x.Day,
            Status = x.Status.ToString(),
            x.Attempts,
            x.Chains,
            x.Stores,
            x.Rows,
            Rejected = DeserializeRejected(x.Rejected),
            x.StoresNoGeo,
            x.Error,
            x.NextAttemptAt
        });

        return Ok(result);
    }

    [HttpGet("match-reviews")]
    public async Task<IActionResult> MatchReviews(
        [FromQuery] MatchReviewStatus? status,
        [FromServices] IMatchReviewRepository reviews,
        CancellationToken ct)
        => Ok(await reviews.GetQueueAsync(status, MaxReviews, ct));

    [HttpPost("match-reviews/{id:int}")]
    public async Task<IActionResult> Decide(
        int id,
        [FromBody] ReviewDecisionRequest request,
        [FromServices] IProductMatcher matcher,
        CancellationToken ct)
    {
        if (request.Confirm is not { } confirm)
            return Error(
                StatusCodes.Status400BadRequest,
                "INVALID_DECISION",
                "A decision is required.");

        try
        {
            var result = await matcher.DecideReviewAsync(
                id,
                confirm,
                User.FindFirstValue(ClaimTypes.NameIdentifier)!,
                ct);

            return result.Applied
                ? Ok(new { status = result.Status.ToString() })
                : Error(
                    StatusCodes.Status409Conflict,
                    "MERGE_CONFLICT",
                    result.ConflictReason!);
        }
        catch (KeyNotFoundException)
        {
            return Error(
                StatusCodes.Status404NotFound,
                "REVIEW_NOT_FOUND",
                "Review not found.");
        }
    }

    [HttpGet("stores")]
    public async Task<IActionResult> Stores(
        [FromQuery] GeoStatus? geoStatus,
        [FromServices] IStoreRepository stores,
        CancellationToken ct)
    {
        if (geoStatus is { } status && !Enum.IsDefined(status))
            return Error(
                StatusCodes.Status400BadRequest,
                "INVALID_GEO_STATUS",
                "geoStatus must be 0, 1 or 2.");

        return Ok(await stores.ListStoresAsync(geoStatus, ct));
    }

    [HttpPut("settings/fuel-price")]
    public async Task<IActionResult> FuelPrice(
        [FromBody] FuelPriceRequest request,
        [FromServices] AppDbContext db,
        CancellationToken ct)
    {
        if (request.PriceEur <= 0 || request.PriceEur > 1000)
        {
            return Error(
                StatusCodes.Status400BadRequest,
                "INVALID_FUEL_PRICE",
                "Fuel price must be greater than 0 and no more than 1000 EUR.");
        }

        var setting = await db.AppSettings
            .SingleOrDefaultAsync(x => x.Key == FuelPriceKey, ct);

        if (setting is null)
        {
            setting = new AppSettingEntity
            {
                Key = FuelPriceKey,
                Value = request.PriceEur.ToString(
                    "0.00",
                    CultureInfo.InvariantCulture)
            };

            db.AppSettings.Add(setting);
        }
        else
        {
            setting.Value = request.PriceEur.ToString(
                "0.00",
                CultureInfo.InvariantCulture);
        }

        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            priceEur = request.PriceEur
        });
    }

    [HttpPost("imports/{day}/retry")]
    public async Task<IActionResult> RetryImport(
        DateOnly day,
        [FromServices] AppDbContext db,
        [FromServices] IImportRetryService retryService,
        CancellationToken ct)
    {
        var run = await db.ImportRuns
            .SingleOrDefaultAsync(x => x.Day == day, ct);

        if (run is null)
        {
            await retryService.ExecuteAttemptAsync(day, ct);
        }
        else if (run.Status == ImportStatus.Incomplete)
        {
            if (run.Attempts >= 4)
            {
                return Error(
                    StatusCodes.Status409Conflict,
                    "MAX_ATTEMPTS_REACHED",
                    "Maximum number of import attempts has been reached.");
            }

            await retryService.RetryIncompleteAsync(day, ct);
        }
        else if (run.Status == ImportStatus.Failed)
        {
            run.Attempts = 0;
            run.Status = ImportStatus.Pending;
            run.NextAttemptAt = null;
            run.Error = null;

            await db.SaveChangesAsync(ct);

            await retryService.ExecuteAttemptAsync(day, ct);
        }
        else
        {
            return Error(
                StatusCodes.Status409Conflict,
                "IMPORT_NOT_RETRYABLE",
                "Only missing, incomplete or failed imports can be processed.");
        }

        var updated = await db.ImportRuns
            .AsNoTracking()
            .SingleAsync(x => x.Day == day, ct);

        return Ok(new
        {
            day = updated.Day,
            status = updated.Status.ToString(),
            attempts = updated.Attempts,
            chains = updated.Chains,
            stores = updated.Stores,
            rows = updated.Rows,
            error = updated.Error
        });
    }

    private static Dictionary<string, int> DeserializeRejected(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, int>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private ObjectResult Error(int status, string errorCode, string title)
        => Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                ["errorCode"] = errorCode
            });
}

public sealed record ReviewDecisionRequest(bool? Confirm);

public sealed record FuelPriceRequest(decimal PriceEur);
