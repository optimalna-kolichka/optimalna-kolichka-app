using System.Text;
using System.Text.RegularExpressions;

namespace Basket.Domain.Matching;

/// <summary>Привеждане на наименованието за сравнение: norm от т. 5.2.3.</summary>
public static partial class ProductName
{
    private static readonly HashSet<string> ServiceWords = ["бр", "пакет", "щанд", "промо"];

    private static readonly (string Latin, string Cyrillic)[] Digraphs =
        [("sht", "щ"), ("sh", "ш"), ("ch", "ч"), ("zh", "ж"), ("ts", "ц"), ("yu", "ю"), ("ya", "я")];

    // a…z поред; c е „к“ заради марките (Coca, Activia), x е „х“ заради „6 x 0,5 л“.
    private const string Letters = "абкдефгхийклмнопкрстуввхйз";

    // Числото и буквите до него са отделни думи, за да е „1,5л“ същото като „1.5 л“.
    [GeneratedRegex(@"[0-9]+(?:[.,][0-9]+)?|\p{L}+")]
    private static partial Regex Word();

    /// <summary>Малки букви и латиница към кирилица.</summary>
    public static string ToCyrillic(string name)
    {
        var text = name.ToLowerInvariant();
        foreach (var (latin, cyrillic) in Digraphs)
            text = text.Replace(latin, cyrillic, StringComparison.Ordinal);

        var result = new StringBuilder(text.Length);
        foreach (var c in text)
            result.Append(char.IsAsciiLetterLower(c) ? Letters[c - 'a'] : c);
        return result.ToString();
    }

    /// <summary>Думите без служебните, подредени по азбучен ред.</summary>
    public static string Normalize(string name)
        => string.Join(' ', Words(name).Order(StringComparer.Ordinal));

    internal static IEnumerable<string> Words(string name)
        => Word().Matches(ToCyrillic(name))
            .Select(m => m.Value.Replace(',', '.'))
            .Where(w => !ServiceWords.Contains(w));
}
