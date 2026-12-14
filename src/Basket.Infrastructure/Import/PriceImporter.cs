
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
        const string sql = """
            WITH duplicate_groups AS
            (
                SELECT
                    "ChainName",
                    "Ekatte",
                    "StoreName",
                    "ProductCode"
                FROM "PriceImportStage"
                GROUP BY
                    "ChainName",
                    "Ekatte",
                    "StoreName",
                    "ProductCode"
                HAVING COUNT(*) > 1
            ),
            deleted AS
            (
                DELETE FROM "PriceImportStage" AS stage
                USING duplicate_groups AS duplicates
                WHERE stage."ChainName" = duplicates."ChainName"
                  AND stage."Ekatte" = duplicates."Ekatte"
                  AND stage."StoreName" = duplicates."StoreName"
                  AND stage."ProductCode" = duplicates."ProductCode"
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

            // Check completeness BEFORE changing existing prices.
            completeness = await _stage.CheckCompletenessAsync(
                day, connection, transaction, ct);

            if (!completeness.IsComplete)
            {
                await transaction.RollbackAsync(CancellationToken.None);

                await using var incompleteTransaction =
                    await connection.BeginTransactionAsync(ct);

                await _stage.RecordIncompleteImportAsync(
                    day,
                    rows,
                    rejected,
                    completeness,
                    connection,
                    incompleteTransaction,
                    ct);

                await incompleteTransaction.CommitAsync(ct);

                return new ImportResult(
                    day,
                    ImportStatus.Incomplete,
                    0,
                    completeness.Chains,
                    completeness.Stores,
                    rows,
                    rejected,
                    completeness.StoresNoGeo,
                    "Chain/store counts differ from the previous calendar day.");
            }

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
                day, connection, transaction, ct);

            var result = await _stage.RecordDailyImportAsync(
                day,
                rows,
                rejected,
                connection,
                transaction,
                ct);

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
