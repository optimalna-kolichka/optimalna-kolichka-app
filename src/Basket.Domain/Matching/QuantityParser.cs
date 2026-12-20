using System.Globalization;
using System.Text.RegularExpressions;
using Basket.Domain.Models;

namespace Basket.Domain.Matching;

/// <summary>Количество от наименованието и единична цена (FR-08, т. 5.2.3).</summary>
public static partial class QuantityParser
{
    // Пакетът се пробва пръв: единичният шаблон би хванал само „0,5 л“ от „6 x 0,5 л“.
    [GeneratedRegex(@"([0-9]+)\s*(?:бр\.?)?\s*х\s*([0-9]+(?:[.,][0-9]+)?)\s*(кг|гр|г|мл|л)(?![а-я])")]
    private static partial Regex Pack();

    [GeneratedRegex(@"([0-9]+(?:[.,][0-9]+)?)\s*(кг|гр|г|мл|л|бр)(?![а-я])")]
    private static partial Regex Single();

    // Стока на тегло („БАНАНИ КГ“): цената е за 1 кг. Пробва се последно, числото има предимство.
    [GeneratedRegex(@"(?<![а-я])кг(?![а-я])")]
    private static partial Regex PerKilogram();

    /// <summary>Количеството в кг, л или бр; null, когато не се разпознава.</summary>
    public static ParsedQuantity? Parse(string productName)
    {
        var name = ProductName.ToCyrillic(productName);

        if (Pack().Matches(name).LastOrDefault() is { } pack)
            return InBaseUnit(pack.Groups[2].Value, pack.Groups[3].Value, pack.Groups[1].Value);

        if (Single().Matches(name).LastOrDefault() is { } single)
            return InBaseUnit(single.Groups[1].Value, single.Groups[2].Value, "1");

        return PerKilogram().IsMatch(name) ? new(1m, UnitOfMeasure.Kg) : null;
    }

    /// <summary>u = p / q в €/кг, €/л или €/бр; null при неразпознато количество.</summary>
    public static decimal? UnitPrice(decimal price, ParsedQuantity? quantity) => price / quantity?.Quantity;

    private static ParsedQuantity? InBaseUnit(string amount, string unit, string count)
    {
        // Имената идват от чужд файл: твърде дълго число не бива да спира вноса.
        if (!decimal.TryParse(amount.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var q)
            || !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            || q <= 0 || n <= 0 || q > MaxQuantity / n)
            return null;

        return unit switch
        {
            "кг" => new(n * q, UnitOfMeasure.Kg),
            "г" or "гр" => new(n * q / 1000, UnitOfMeasure.Kg),
            "л" => new(n * q, UnitOfMeasure.L),
            "мл" => new(n * q / 1000, UnitOfMeasure.L),
            _ => new(n * q, UnitOfMeasure.Pc),
        };
    }

    /// <summary>Над това числото е код или грешка, а не количество.</summary>
    private const decimal MaxQuantity = 1_000_000;
}
