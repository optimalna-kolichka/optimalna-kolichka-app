using Basket.Domain.Models;
using Basket.Infrastructure.Geo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Геокодиране на адреса на потребителя (FR-06). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Route("api/geocode")]
public class GeoController : ControllerBase
{
    public const int MaxQueryLength = 200;

    // ?q= → { lat, lon, displayName }; 404 ненамерен; 429; 503 недостъпен Nominatim
    [HttpGet]
    [EnableRateLimiting("geocode")]
    public async Task<IActionResult> Geocode([FromQuery] string? q, [FromServices] AddressResolver resolver, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > MaxQueryLength)
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "INVALID_ADDRESS",
                $"Адресът трябва да е между 1 и {MaxQueryLength} знака.");

        try
        {
            var hit = await resolver.ResolveAsync(q, ct);
            return hit is null
                ? ApiProblems.Create(StatusCodes.Status404NotFound, "ADDRESS_NOT_FOUND", $"Адресът „{q.Trim()}“ не е намерен.")
                : Ok(new GeocodeResponse(hit.Location.Lat, hit.Location.Lon, hit.DisplayName));
        }
        catch (GeocodingUnavailableException)
        {
            return ApiProblems.Create(StatusCodes.Status503ServiceUnavailable, "GEOCODER_UNAVAILABLE",
                "Търсенето на адреси временно не работи.");
        }
    }
}

public record GeocodeResponse(double Lat, double Lon, string DisplayName);
