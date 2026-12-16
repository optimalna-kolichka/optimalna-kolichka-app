namespace Basket.Domain.Models;

/// <summary>Търсене на продукт (FR-07): по думи от наименованието, по група на КЗП или и двете.</summary>
/// <param name="Origin">Без изходна точка се връщат най-евтините оферти, независимо от мястото.</param>
public record ProductQuery(string? Text, short? Category, GeoPoint? Origin, double RadiusKm);

/// <summary>Общ продукт с офертите му, най-евтината първа. Unit е кг, л, бр или оп.</summary>
public record ProductSearchResult(int ProductId, string Name, string Unit, IReadOnlyList<ProductOffer> Offers);

/// <summary>Текущата цена на продукт в един обект. UnitPrice е null при неразпознато количество (FR-08).</summary>
public record ProductOffer(
    int ChainProductId,
    int StoreId,
    string Chain,
    double? Lat,
    double? Lon,
    decimal Price,
    decimal? PromoPrice,
    decimal? UnitPrice,
    string? PromoClass,
    bool IsTestData);
