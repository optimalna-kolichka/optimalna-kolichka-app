using System.Globalization;
using System.Text.RegularExpressions;
using Basket.Domain.Models;

namespace Basket.Domain.Matching;

/// <summary>Количество от наименованието и единична цена (FR-08, т. 5.2.3).</summary>
public static partial class QuantityParser
{
    // Пакетът се пробва пръв: единичният шаблон би хванал само „0,5 л“ от „6 x 0,5 л“.
    // „20*2Г“ също е пакет, но „*“ след интервал е знак на веригата („231-260  *2КГ.**“).
    [GeneratedRegex(@"([0-9]+)\s*(?:бр\.?)?\s*(?:х|(?<=[0-9])\*)\s*([0-9]+(?:[.,][0-9]+)?)\s*(кг|гр|г|мл|л)(?![а-я])")]
    private static partial Regex Pack();

    [GeneratedRegex(@"([0-9]+(?:[.,][0-9]+)?)\s*(кг|гр|г|мл|л|бр)(?![а-я])")]
    private static partial Regex Single();

    // Стока на тегло („БАНАНИ КГ“): цената е за 1 кг. Пробва се последно, числото има предимство.
    [GeneratedRegex(@"(?<![а-я])кг(?![а-я])")]
    private static partial Regex PerKilogram();

    // Възраст в детски стоки („ПАСТА 50МЛ 3-8Г“, „1-3 г.“, „ДО 6Г“) и отлежаване („ОТЛЕЖАЛА 6Г“), не грамове.
    [GeneratedRegex(@"(?:[0-9]{1,2}\s*-|(?<![а-я])до|отлежала)\s*(?:1[0-2]|[0-9])\s*г(?![а-я])")]
    private static partial Regex AgeRange();

    // Броят в кашона след количеството („0.75л х6бр“, „1кг ПАКЕТ х10бр“): цената е за една бройка.
    [GeneratedRegex(@"(?<=[0-9]\s*(?:кг|гр|г|мл|л)(?![а-я]).*?)[х*]\s*[0-9]+\s*бр(?![а-я])")]
    private static partial Regex CaseCount();

    [GeneratedRegex(@"^[0-9]+[.,][0-9]{3}$")]
    private static partial Regex ThousandsSeparator();

    /// <summary>Количеството в кг, л или бр; null, когато не се разпознава.</summary>
    public static ParsedQuantity? Parse(string productName)
    {
        var name = CaseCount().Replace(AgeRange().Replace(ProductName.ToCyrillic(productName), " "), " ");

        if (Pack().Matches(name).LastOrDefault() is { } pack
            && InBaseUnit(pack.Groups[2].Value, pack.Groups[3].Value, pack.Groups[1].Value) is { } packed)
            return packed;

        if (Single().Matches(name).LastOrDefault() is { } single
            && InBaseUnit(single.Groups[1].Value, single.Groups[2].Value, "1") is { } one)
            return one;

        return PerKilogram().IsMatch(name) ? new(1m, UnitOfMeasure.Kg) : null;
    }

    /// <summary>u = p / q в €/кг, €/л или €/бр; null при неразпознато количество.</summary>
    public static decimal? UnitPrice(decimal price, ParsedQuantity? quantity) => price / quantity?.Quantity;

    private static ParsedQuantity? InBaseUnit(string amount, string unit, string count)
    {
        // „075Л“ е 0,75 л с пропусната запетая; „0700МЛ“ си е 700 мл.
        if (unit is "кг" or "л" && amount.Length > 1 && amount[0] == '0' && amount.All(char.IsAsciiDigit))
            amount = "0." + amount[1..];

        // Имената идват от чужд файл: твърде дълго число не бива да спира вноса.
        if (!decimal.TryParse(amount.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var q)
            || !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            || q <= 0 || n <= 0 || q > MaxQuantity / n)
            return null;

        // Под 1 г или мл няма храна: „0.400ГР“ и „0,75 МЛ“ са килограми и литри; „2.200мл“ е с точка за хиляди.
        var perThousand = q < 1 || ThousandsSeparator().IsMatch(amount) ? 1 : 1000;
        ParsedQuantity result = unit switch
        {
            "кг" => new(n * q, UnitOfMeasure.Kg),
            "г" or "гр" => new(n * q / perThousand, UnitOfMeasure.Kg),
            "л" => new(n * q, UnitOfMeasure.L),
            "мл" => new(n * q / perThousand, UnitOfMeasure.L),
            _ => new(n * q, UnitOfMeasure.Pc),
        };

        // Над 100 кг или л е калибър („маслини 201-260кг“), а не тегло на опаковка.
        return result.Unit != UnitOfMeasure.Pc && result.Quantity > MaxWeight ? null : result;
    }

    /// <summary>Над това числото е код или грешка, а не количество.</summary>
    private const decimal MaxQuantity = 1_000_000;

    private const decimal MaxWeight = 100;
}
