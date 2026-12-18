using System.Security.Claims;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Optimization;
using Basket.Domain.Snapshot;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Basket.Api.Controllers;

/// <summary>
/// Оптимизация на кошницата (FR-14 до FR-20). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.
/// Контролерът не смята: събира кандидатите от StoreLocator и цените от PriceSnapshotCache и ги подава
/// на оптимизатора; при неуспех подробностите идват от BasketDiagnostics (Фиг. 4).
/// </summary>
[ApiController]
[Authorize]
[Route("api/basket")]
public class BasketController(
    PriceSnapshotCache prices,
    IStoreLocator locator,
    IBasketOptimizer optimizer,
    IBasketDiagnostics diagnostics) : ControllerBase
{
    [HttpPost("optimize")]
    public async Task<IActionResult> Optimize(
        [FromBody] OptimizeRequest request,
        [FromServices] ISettingsRepository settings,
        CancellationToken ct)
    {
        // Позициите: от списъка (собственик или член) или подадени в заявката.
        IReadOnlyList<BasketItem> items;
        if (request.ListId is not null && request.Items is not null)
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "INVALID_ITEMS",
                "Подайте или listId, или items, не и двете.");
        if (request.ListId is { } listId)
        {
            var lists = HttpContext.RequestServices.GetService<IShoppingListService>();
            if (lists is null)
                return ApiProblems.Create(StatusCodes.Status501NotImplemented, "LISTS_NOT_AVAILABLE",
                    "Списъците още не са налични; подайте позициите в items.");
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            try
            {
                var list = await lists.GetAsync(listId, userId, ct);
                items = list.Items.Select(i => new BasketItem(i.ChainProductId, i.CanonicalId, i.AnyEquivalent, i.Qty)).ToList();
            }
            catch (Exception ex) when (ex is KeyNotFoundException or UnauthorizedAccessException)
            {
                return ApiProblems.Create(StatusCodes.Status404NotFound, "LIST_NOT_FOUND", "Списъкът не съществува или не е ваш.");
            }
        }
        else
        {
            if (request.Items?.Any(i => i is null) == true)
                return ApiProblems.Create(StatusCodes.Status400BadRequest, "INVALID_ITEMS", "Празна позиция в items.");
            items = (request.Items ?? []).Select(i => new BasketItem(
                i.ChainProductId, i.CanonicalId, i.AnyEquivalent ?? i.CanonicalId is not null, i.Qty)).ToList();
        }

        var fuelPrice = request.FuelPriceEur ?? await settings.GetFuelPriceAsync(ct) ?? OptimizationDefaults.FuelPriceEur;
        var (query, error) = OptimizeRequestValidator.Build(request, items, fuelPrice);
        if (error is not null)
            return ApiProblems.Create(StatusCodes.Status400BadRequest, error.Value.Code, error.Value.Message);

        // Една заявка работи с една снимка, дори ако междувременно дойде нова.
        var snapshot = prices.Current;
        if (snapshot.PricesDate is null)
            return ApiProblems.Create(StatusCodes.Status503ServiceUnavailable, "PRICES_UNAVAILABLE",
                "Цените още не са заредени.");

        // FR-11: конкретен продукт и „всеки еквивалент“ на неговия общ продукт не може заедно.
        var equivalents = query!.Items.Where(i => i.AnyEquivalent).Select(i => i.CanonicalId).ToHashSet();
        var clash = query.Items.Select((item, index) => (item, index)).FirstOrDefault(x =>
            !x.item.AnyEquivalent && snapshot.CanonicalOf(x.item.ChainProductId!.Value) is { } c && equivalents.Contains(c));
        if (clash.item is not null)
            return ApiProblems.Create(StatusCodes.Status400BadRequest, "INVALID_ITEMS",
                $"Позиция {clash.index + 1}: продуктът е в списъка и като „всеки еквивалент“.");

        return Run(query, snapshot);
    }

    /// <summary>Изчислението за вече проверена заявка.</summary>
    internal IActionResult Run(BasketQuery query, PriceSnapshot? pinned = null)
    {
        var snapshot = pinned ?? prices.Current;
        var objective = OptimizationObjectives.For(query);

        // FR-06: кандидати са само обектите, които предлагат поне една позиция.
        var allowed = query.Items.SelectMany(snapshot.StoresOffering).ToHashSet();
        var candidates = locator.FindCandidates(query.Origin, query.RadiusKm, allowed);
        var matrix = PriceSnapshotCache.BuildPriceMatrix(snapshot, query.Items, candidates);

        var outcome = optimizer.Optimize(query, matrix, candidates.Distances, objective);
        return outcome switch
        {
            BasketResult result => Ok(OptimizeResponse.From(result, query, candidates, snapshot)),
            BasketFailure failure => Unprocessable(diagnostics.Explain(failure, query, candidates, objective, snapshot)),
            _ => throw new InvalidOperationException(),
        };
    }

    private static ObjectResult Unprocessable(BasketDiagnosis d)
    {
        var problem = ApiProblems.Create(StatusCodes.Status422UnprocessableEntity, d.Code.ToErrorCode(),
            "Кошницата не може да бъде изпълнена.");
        var details = (ProblemDetails)problem.Value!;
        details.Title = "Кошницата не може да бъде изпълнена";

        if (d.Code == BasketFailureCode.ProductUnavailable)
        {
            details.Extensions["products"] = d.Products.Select(p => new
            {
                itemIndex = p.ItemIndex,
                productName = p.ProductName,
                nearestStore = p.NearestStore is { } s
                    ? new { storeId = s.StoreId, chain = s.Chain, address = s.Address, distanceKm = s.DistanceKm }
                    : null,
                notSelected = p.NotSelected,
            }).ToList();
        }

        Add(details, "minRadiusKm", d.MinRadiusKm);
        Add(details, "minMaxTourKm", d.MinMaxTourKm);
        if (d.MinStores is { } minStores)
            details.Extensions["minStores"] = minStores.Value;
        if (d.MoreThanThree)
            details.Extensions["moreThanThree"] = true;
        return problem;
    }

    private static void Add(ProblemDetails details, string name, MinValue<double>? value)
    {
        if (value is null)
            return;
        details.Extensions[name] = value.Value;
        if (value.OutOfRange)
            details.Extensions[name + "OutOfRange"] = true;
    }
}

public record OriginDto(double? Lat, double? Lon);

public record OptimizeItemDto(int? ChainProductId, int? CanonicalId, bool? AnyEquivalent, decimal Qty);

public record OptimizeRequest(
    int? ListId,
    IReadOnlyList<OptimizeItemDto>? Items,
    OriginDto? Origin,
    double? RadiusKm,
    int? K,
    string? Mode,
    double? ConsumptionL100,
    decimal? FuelPriceEur,
    double? MaxTourKm);

/// <summary>Проверката на параметрите по т. 4.2 от спецификацията и FR-11; грешният параметър се назовава.</summary>
public static class OptimizeRequestValidator
{
    /// <summary>Горната граница, която ползва и администраторската настройка на цената.</summary>
    public const decimal MaxFuelPriceEur = 1000m;

    public static (BasketQuery? Query, (string Code, string Message)? Error) Build(
        OptimizeRequest r, IReadOnlyList<BasketItem> items, decimal fuelPrice)
    {
        if (r.Origin?.Lat is not (>= -90 and <= 90) || r.Origin.Lon is not (>= -180 and <= 180))
            return Fail("INVALID_ORIGIN", "origin трябва да има lat от -90 до 90 и lon от -180 до 180.");

        var radius = r.RadiusKm ?? OptimizationDefaults.RadiusKm;
        if (double.IsNaN(radius) || radius is < OptimizationLimits.MinRadiusKm or > OptimizationLimits.MaxRadiusKm)
            return Fail("INVALID_RADIUS", "radiusKm трябва да е от 0,5 до 20 км.");

        var k = r.K ?? OptimizationDefaults.K;
        if (k is < OptimizationLimits.MinK or > OptimizationLimits.MaxK)
            return Fail("INVALID_K", "k трябва да е 1, 2 или 3.");

        OptimizationMode mode;
        if (r.Mode is null)
            mode = OptimizationDefaults.Mode;
        else if (!Enum.TryParse(r.Mode, ignoreCase: true, out mode) || !Enum.IsDefined(mode) || int.TryParse(r.Mode, out _))
            return Fail("INVALID_MODE", "mode трябва да е Car или Walk.");

        var consumption = r.ConsumptionL100 ?? OptimizationDefaults.ConsumptionL100;
        if (double.IsNaN(consumption)
            || consumption is < OptimizationLimits.MinConsumptionL100 or > OptimizationLimits.MaxConsumptionL100)
            return Fail("INVALID_CONSUMPTION", "consumptionL100 трябва да е от 3 до 20 л/100 км.");

        if (fuelPrice is <= 0 or > MaxFuelPriceEur)
            return Fail("INVALID_FUEL_PRICE", "fuelPriceEur трябва да е по-голяма от 0 и до 1000 €/л.");

        var maxTour = r.MaxTourKm ?? OptimizationDefaults.MaxTourKm;
        if (double.IsNaN(maxTour) || maxTour is < OptimizationLimits.MinTourKm or > OptimizationLimits.MaxTourKm
            || Math.Abs(maxTour * 2 - Math.Round(maxTour * 2)) > 1e-9)
            return Fail("INVALID_MAX_TOUR", "maxTourKm трябва да е от 0,5 до 10 км през 0,5 км.");

        if (ValidateItems(items) is { } itemError)
            return Fail("INVALID_ITEMS", itemError);

        var origin = new GeoPoint(r.Origin.Lat.Value, r.Origin.Lon.Value);
        return (new BasketQuery(items, origin, radius, k, mode, consumption, fuelPrice, maxTour), null);
    }

    private static string? ValidateItems(IReadOnlyList<BasketItem> items)
    {
        if (items.Count == 0)
            return "Оптимизацията иска поне една позиция.";
        if (items.Count > OptimizationLimits.MaxItems)
            return $"Най-много {OptimizationLimits.MaxItems} позиции.";

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var n = i + 1;
            if ((item.ChainProductId is null) == (item.CanonicalId is null))
                return $"Позиция {n}: точно едно от chainProductId и canonicalId.";
            if (item.AnyEquivalent != (item.CanonicalId is not null))
                return item.AnyEquivalent
                    ? $"Позиция {n}: anyEquivalent е само за canonicalId."
                    : $"Позиция {n}: canonicalId означава „всеки еквивалент“ (anyEquivalent = true).";
            if (item.Quantity <= 0 || item.Quantity > 1000)
                return $"Позиция {n}: qty трябва да е положително число.";
            if (!item.AnyEquivalent && item.Quantity != decimal.Truncate(item.Quantity))
                return $"Позиция {n}: за конкретен продукт qty е цял брой опаковки.";
        }

        if (items.Where(i => i.ChainProductId is not null).GroupBy(i => i.ChainProductId).Any(g => g.Count() > 1)
            || items.Where(i => i.CanonicalId is not null).GroupBy(i => i.CanonicalId).Any(g => g.Count() > 1))
            return "Един продукт е два пъти в списъка.";

        return null;
    }

    private static (BasketQuery?, (string, string)?) Fail(string code, string message) => (null, (code, message));
}

/// <summary>Отговорът при успех (FR-19, т. 4.2.2).</summary>
public static class OptimizeResponse
{
    public static object From(BasketResult r, BasketQuery query, CandidateSet candidates, PriceSnapshot snapshot)
    {
        var byId = candidates.Stores.ToDictionary(s => s.StoreId);
        object Store(int id)
        {
            var s = byId[id];
            return new { id = s.StoreId, chain = s.Chain, address = s.Address, lat = s.Location.Lat, lon = s.Location.Lon };
        }

        return new
        {
            candidates = candidates.Stores.Select(s => new
            {
                id = s.StoreId, chain = s.Chain, address = s.Address,
                lat = s.Location.Lat, lon = s.Location.Lon, distanceKm = Math.Round(s.DistanceKm, 2),
            }),
            stores = r.StoreIdsInVisitOrder.Select(Store),
            lines = r.Lines.Select(l => new
            {
                itemIndex = l.ItemIndex + 1,
                productName = snapshot.ProductName(new BasketItem(l.ChainProductId, null, false, 1)),
                storeId = l.StoreId,
                chainProductId = l.ChainProductId,
                packPrice = l.PackPrice,
                unitPrice = l.UnitPrice,
                packs = l.Packs,
                sum = l.Sum,
                promoClass = l.PromoClass?.ToString(),
            }),
            basketPrice = r.BasketPrice,
            tourKm = Math.Round(r.TourKm, 3),
            fuelCost = r.FuelCost,
            totalCost = r.TotalCost,
            mode = query.Mode.ToString(),
            bestSingleStore = r.BestSingleStoreId is { } single
                ? new { id = single, chain = byId[single].Chain, address = byId[single].Address, totalCost = r.BestSingleStoreCost }
                : null,
            savings = r.Savings,
            pricesDate = r.PricesDate,
        };
    }
}
