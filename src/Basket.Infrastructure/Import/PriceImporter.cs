
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Basket.Infrastructure.Import;

public sealed class PriceImporter : IPriceImporter
{
    private readonly AppDbContext _dbContext;
    private readonly IKzpOpenDataClient _kzpClient;
    private readonly KzpZipReader _zipReader;
    private readonly PriceImportStage _stage;

    public PriceImporter(
        AppDbContext dbContext,
        IKzpOpenDataClient kzpClient,
        KzpZipReader zipReader,
        PriceImportStage stage)
    {
        _dbContext = dbContext;
        _kzpClient = kzpClient;
        _zipReader = zipReader;
        _stage = stage;
    }

    private async Task<IReadOnlyList<KzpChainImportSummary>> CopyToStageAsync(
        byte[] archiveBytes,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        await _stage.CreateAsync(connection, transaction, ct);

        using var importer = connection.BeginBinaryImport(
            """
            COPY "PriceImportStage"
            (
                "ChainName",
                "Ekatte",
                "StoreName",
                "ProductName",
                "ProductCode",
                "Category",
                "Retail",
                "Promo"
            )
            FROM STDIN (FORMAT BINARY)
            """);

        var summaries = _zipReader.Process(
            archiveBytes,
            (chainName, row, validation) =>
            {
                _stage.Write(
                    importer,
                    chainName,
                    row,
                    validation.RetailPrice,
                    validation.PromoPrice);
            });

        importer.Complete();

        return summaries;
    }

    private static async Task<int> RejectDuplicatesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        // FR-02 (г): при повторен запис за същия продукт, обект и ден се приема първият.
        const string sql = """
            WITH later_copies AS
            (
                SELECT "RowNo"
                FROM
                (
                    SELECT
                        "RowNo",
                        ROW_NUMBER() OVER (
                            PARTITION BY "ChainName", "Ekatte", "StoreName", "ProductCode"
                            ORDER BY "RowNo") AS copy
                    FROM "PriceImportStage"
                ) numbered
                WHERE copy > 1
            ),
            deleted AS
            (
                DELETE FROM "PriceImportStage"
                WHERE "RowNo" IN (SELECT "RowNo" FROM later_copies)
                RETURNING 1
            )
            SELECT COUNT(*) FROM deleted;
            """;

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct));
    }

    public async Task<ImportResult> ImportDayAsync(
        DateOnly day,
        CancellationToken ct)
    {
        var archiveBytes = await _kzpClient.DownloadArchiveAsync(day, ct);

        var connection =
            (NpgsqlConnection)_dbContext.Database.GetDbConnection();

        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(ct);

        await using var transaction =
            await connection.BeginTransactionAsync(ct);

        IReadOnlyList<KzpChainImportSummary> summaries;
        Dictionary<string, int> rejected;
        ImportCompleteness completeness;
        int rows;

        try
        {
            await _stage.ValidateImportDayAsync(
                day, connection, transaction, ct);

            summaries = await CopyToStageAsync(
    archiveBytes, connection, transaction, ct);

            await _stage.CreateIndexesAsync(
                connection, transaction, ct);

            var duplicateCount = await RejectDuplicatesAsync(
                connection, transaction, ct);

            rejected = new Dictionary<string, int>();

            foreach (var summary in summaries)
            {
                foreach (var item in summary.Rejected)
                {
                    rejected[item.Key] =
                        rejected.GetValueOrDefault(item.Key) + item.Value;
                }
            }

            if (duplicateCount > 0)
                rejected["duplicate"] = duplicateCount;

            rows = Math.Max(
                0,
                summaries.Sum(x => x.Rows) - duplicateCount);

            // FR-02: архив без нито един валиден запис се смята за повреден (FR-03).
            if (rows == 0)
                throw new InvalidDataException("В архива няма нито един валиден запис.");

            // Check completeness BEFORE changing existing prices.
            completeness = await _stage.CheckCompletenessAsync(
                day, connection, transaction, ct);

            var importStatus = completeness.IsComplete
      ? ImportStatus.Success
      : ImportStatus.Incomplete;

            // FR-04: отчетът показва липсващите вериги.
            string? importError = completeness.IsComplete
                ? null
                : $"Непълен архив: {completeness.Chains} вериги и {completeness.Stores} обекта. " +
                  (completeness.MissingChains is null ? "" : $"Липсващи вериги: {completeness.MissingChains}. ") +
                  (completeness.MissingStores == 0 ? "" : $"Липсващи обекти: {completeness.MissingStores}.");
            await _stage.PrepareReimportDayAsync(
                day, connection, transaction, ct);

            await _stage.MergeEntitiesAsync(
     connection, transaction, ct);

            await using (var analyzeCommand = new NpgsqlCommand(
                """
    ANALYZE "Chains";
    ANALYZE "Stores";
    ANALYZE "ChainProducts";
    ANALYZE "PriceIntervals";
    """,
                connection,
                transaction))
            {
                await analyzeCommand.ExecuteNonQueryAsync(ct);
            }

            await _stage.MergePricesAsync(
    day,
    importStatus,
    connection,
    transaction,
    ct);

            var result = await _stage.RecordDailyImportAsync(
     day,
     rows,
     rejected,
     connection,
     transaction,
     ct,
     importStatus,
     importError);

            await transaction.CommitAsync(ct);

            return result;
        }
        catch
        {
            if (transaction.Connection is not null)
                await transaction.RollbackAsync(CancellationToken.None);

            throw;
        }
    }
}
