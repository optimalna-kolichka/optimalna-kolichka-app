using System.Text;
using System.Text.RegularExpressions;

namespace Basket.Domain.Matching;

/// <summary>Привеждане на наименованието за сравнение: norm от т. 5.2.3.</summary>
public static partial class ProductName
{
    private static readonly HashSet<string> ServiceWords = ["бр", "пакет", "щанд", "промо"];

    // Вид стока, опаковка и съкращения: веригите ги пишат различно за един и същ продукт. Не участват само в
    // DistinctiveWords; в norm остават, за да не се променя T.
    private static readonly HashSet<string> CommonWords =
    [
        "със", "за", "от", "на", "вак", "вакуум", "кутия", "кут", "бутилка", "буркан", "пет", "рп", "бдс", "знп", "год", "мес",
        "зъби", "паста", "пз", "вино", "чай", "шампоан", "сапун", "пюре", "шоколад", "кафе", "мляно", "мляко", "кисело", "прясно",
        "км", "сирене", "кашкавал", "кроасан", "кърпи", "влажни", "мокри", "лютеница", "хляб", "макарони", "спагети",
        "наденица", "шпек", "ракия", "препарат", "съдове",
    ];

    private static readonly (string Latin, string Cyrillic)[] Digraphs =
        [("sht", "щ"), ("sh", "ш"), ("ch", "ч"), ("zh", "ж"), ("ts", "ц"), ("yu", "ю"), ("ya", "я")];

    // a…z поред; c е „к“ заради марките (Coca, Activia), x е „х“ заради „6 x 0,5 л“.
    private const string Letters = "абкдефгхийклмнопкрстуввхйз";

    // Числото и буквите до него са отделни думи, за да е „1,5л“ същото като „1.5 л“.
    [GeneratedRegex(@"[0-9]+(?:[.,][0-9]+)?|\p{L}+")]
    private static partial Regex Word();

    [GeneratedRegex(@"[0-9]+(?:[.,][0-9]+)?\s*(?:кг|гр|г|мл|л|бр)(?!\p{L})")]
    private static partial Regex Quantity();

    // Вътрешен код на веригата: „БЕБЕЛАН КРУША 190ГР 4218“.
    [GeneratedRegex("^[0-9]{4,}$")]
    private static partial Regex ChainCode();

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

    /// <summary>Думите и числата, по които един продукт се отличава от друг: вкус, вид, масленост, номер.</summary>
    internal static string[] DistinctiveWords(string name)
        => Words(Quantity().Replace(ToCyrillic(name), " "))
            .Where(w => char.IsAsciiDigit(w[0]) ? !ChainCode().IsMatch(w) : w.Length > 1 && !CommonWords.Contains(w))
            .Distinct().ToArray();

    internal static IEnumerable<string> Words(string name)
        => Word().Matches(ToCyrillic(name))
            .Select(m => m.Value.Replace(',', '.'))
            .Where(w => !ServiceWords.Contains(w));
}
