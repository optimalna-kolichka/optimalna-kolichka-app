using System.Text.RegularExpressions;

namespace Basket.Infrastructure.Geo;

/// <summary>
/// Нормализира адрес или име на населено място за сравнение и за ключ в GeocodeCache:
/// малки букви, единични интервали, без „гр.“, „с.“, „кв.“, „ж.к.“ в началото на всяка част.
/// </summary>
public static partial class PlaceNames
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";

        var parts = text.ToLowerInvariant()
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizePart)
            .Where(p => p.Length > 0);

        return string.Join(", ", parts);
    }

    /// <summary>Частите на адреса, разделени със запетая, вече нормализирани.</summary>
    public static IEnumerable<string> Parts(string? text)
        => Normalize(text).Split(", ", StringSplitOptions.RemoveEmptyEntries);

    private static string NormalizePart(string part)
    {
        part = Spaces().Replace(part, " ").Trim();
        part = Prefix().Replace(part, "");
        return part.Trim(' ', '.');
    }

    /// <summary>
    /// Улицата и номерът от полето „Търговски обект“ на КЗП, във вида, който Nominatim намира:
    /// без кода и името на обекта, без „ул.“ и „бул.“ (с тях Nominatim често не намира нищо),
    /// без „№“, етажа и инициалите. null, ако в текста няма улица.
    /// Пример: „123 - Бургас/ул. Транспортна 21“ → „Транспортна 21“.
    /// </summary>
    public static string? StreetAddress(string? kzpObjectName)
    {
        if (string.IsNullOrWhiteSpace(kzpObjectName))
            return null;

        var text = kzpObjectName;
        var marker = text.IndexOf("адрес:", StringComparison.OrdinalIgnoreCase);
        if (marker >= 0)
            text = text[(marker + "адрес:".Length)..];

        var street = StreetKeyword().Match(text);
        if (!street.Success)
            return null;

        var result = street.Groups["rest"].Value.Split(',')[0];
        result = HouseNumberSign().Replace(result, " ");
        result = Initials().Replace(result, "");
        result = Spaces().Replace(result, " ").Trim(' ', '.', '-');
        return result.Any(char.IsLetter) ? result : null;
    }

    /// <summary>
    /// Заявката към Nominatim без „ул.“, „бул.“, „пл.“, „гр.“, „с.“, „ж.к.“, „кв.“ в началото на всяка част:
    /// с тях Nominatim връща друго („гр. Разград“ → археологически обект, „ул. Нишава 165“ → спирка).
    /// „ул. Нишава 165, гр. София“ → „Нишава 165, София“.
    /// </summary>
    public static string ForNominatim(string query)
    {
        var parts = query.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p =>
            {
                p = Spaces().Replace(p, " ");
                p = StreetPrefix().Replace(p, "");
                return Prefix().Replace(p, "").Trim();
            })
            .Where(p => p.Length > 0);
        return string.Join(", ", parts);
    }

    /// <summary>Името на населеното място без „гр.“ или „с.“: „гр. София“ → „София“.</summary>
    public static string WithoutPrefix(string settlement)
        => Prefix().Replace(Spaces().Replace(settlement, " ").Trim(), "").Trim();

    [GeneratedRegex(@"(?:^|[\s,./\-])(?:(?:ул|бул|пл)\.\s*|(?:улица|булевард|площад)\s+)(?<rest>\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex StreetKeyword();

    [GeneratedRegex(@"^(?:(?:ул|бул|пл)\.\s*|(?:улица|булевард|площад)\s+)", RegexOptions.IgnoreCase)]
    private static partial Regex StreetPrefix();

    [GeneratedRegex(@"№|\bNo\.?:?|\bN:", RegexOptions.IgnoreCase)]
    private static partial Regex HouseNumberSign();

    // Инициал пред фамилия: „Г. Бенковски“ → „Бенковски“ (с инициала Nominatim не намира улицата).
    [GeneratedRegex(@"\b\p{Lu}\.\s*(?=\p{L}{2})")]
    private static partial Regex Initials();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    // „гр.“, „град“, „с.“, „село“, „кв.“, „квартал“, „ж.к.“, „жк“ в началото на частта.
    [GeneratedRegex(@"^(гр\.|град\s|с\.|село\s|кв\.|квартал\s|ж\.\s?к\.|жк\s)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Prefix();
}
