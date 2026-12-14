
using System.IO.Compression;

namespace Basket.Infrastructure.Import;

public sealed class KzpZipReader
{
    private readonly KzpCsvParser _csvParser;
    private readonly KzpRowValidator _validator;

    public KzpZipReader(
        KzpCsvParser csvParser,
        KzpRowValidator validator)
    {
        _csvParser = csvParser;
        _validator = validator;
    }

    public IReadOnlyList<KzpChainImportSummary> Process(
    byte[] archiveBytes,
    Action<string, KzpCsvRow, KzpRowValidationResult> onValidRow)
    {
        using var memoryStream = new MemoryStream(archiveBytes);

        using var archive = new ZipArchive(
            memoryStream,
            ZipArchiveMode.Read);

        var summaries = new List<KzpChainImportSummary>();

        foreach (var entry in archive.Entries)
        {
            if (!entry.Name.EndsWith(
                    ".csv",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileName = Path.GetFileNameWithoutExtension(
                entry.Name);

            var rejected = new Dictionary<string, int>();
            var validRows = 0;

            void Reject(string reason)
            {
                rejected[reason] =
                    rejected.GetValueOrDefault(reason) + 1;
            }

            using var stream = entry.Open();

            _csvParser.ReadRows(
                stream,
                row =>
                {
                    var validation = _validator.Validate(row);

                    if (!validation.IsValid)
                    {
                        foreach (var error in validation.Errors)
                        {
                            Reject(error);
                        }

                        return;
                    }

                    onValidRow(fileName, row, validation); validRows++;
                },
                Reject);

            summaries.Add(new KzpChainImportSummary(
                fileName,
                validRows,
                rejected));
        }

        return summaries;
    }

    // Compatibility method for existing tests.
    // Production import should use Process().
    public IReadOnlyList<KzpChainFile> Read(byte[] archiveBytes)
    {
        var rowsByChain = new Dictionary<string, List<KzpCsvRow>>(
            StringComparer.Ordinal);

        var summaries = Process(
            archiveBytes,
            (fileName, row, _) =>
            {
                if (!rowsByChain.TryGetValue(fileName, out var rows))
                {
                    rows = [];
                    rowsByChain[fileName] = rows;
                }

                rows.Add(row);
            });

        return summaries.Select(summary =>
            new KzpChainFile(
                summary.FileName,
                rowsByChain.GetValueOrDefault(
                    summary.FileName) ?? [],
                summary.Rejected))
            .ToList();
    }
}

public sealed record KzpChainImportSummary(
    string FileName,
    int Rows,
    IReadOnlyDictionary<string, int> Rejected);

public sealed record KzpChainFile(
    string FileName,
    IReadOnlyList<KzpCsvRow> Rows,
    IReadOnlyDictionary<string, int> Rejected);
