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

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    // „гр.“, „град“, „с.“, „село“, „кв.“, „квартал“, „ж.к.“, „жк“ в началото на частта.
    [GeneratedRegex(@"^(гр\.|град\s|с\.|село\s|кв\.|квартал\s|ж\.\s?к\.|жк\s)\s*")]
    private static partial Regex Prefix();
}
