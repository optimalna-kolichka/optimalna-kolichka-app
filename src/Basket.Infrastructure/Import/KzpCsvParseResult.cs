namespace Basket.Infrastructure.Import;

public sealed record KzpCsvParseResult(
    IReadOnlyList<KzpCsvRow> Rows,
    IReadOnlyDictionary<string, int> Rejected);