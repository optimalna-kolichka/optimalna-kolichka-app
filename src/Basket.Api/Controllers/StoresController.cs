using Basket.Domain.Models;
using Basket.Infrastructure.Geo;
using Microsoft.AspNetCore.Mvc;

namespace Basket.Api.Controllers;

/// <summary>Обектите в радиус (FR-05, FR-06). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Route("api/stores")]
public class StoresController(StoreLocator locator) : ControllerBase
{
    public const double MinRadiusKm = 0.5;
    public const double MaxRadiusKm = 20;

    // ?lat&lon&radiusKm → [ { id, chain, address, lat, lon } ]; 400 при радиус извън [0,5; 20]
    [HttpGet]
    public IActionResult Get([FromQuery] double? lat, [FromQuery] double? lon, [FromQuery] double? radiusKm)
    {
        if (lat is not (>= -90 and <= 90) || lon is not (>= -180 and <= 180))
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "INVALID_ORIGIN",
                "Изходната точка трябва да има lat от -90 до 90 и lon от -180 до 180.");

        var radius = radiusKm ?? OptimizationDefaults.RadiusKm;
        if (radius is < MinRadiusKm or > MaxRadiusKm || double.IsNaN(radius))
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "INVALID_RADIUS",
                $"Радиусът трябва да е от {MinRadiusKm:0.0} до {MaxRadiusKm:0} км, а е {radius} км.");

        var stores = locator.StoresWithin(new GeoPoint(lat.Value, lon.Value), radius)
            .Select(s => new StoreResponse(s.StoreId, s.Chain, s.Address, s.Location.Lat, s.Location.Lon));

        return Ok(stores);
    }
}

public record StoreResponse(int Id, string Chain, string Address, double Lat, double Lon);
