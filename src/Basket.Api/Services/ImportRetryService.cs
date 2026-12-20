
using System.Diagnostics;
using Basket.Domain.Snapshot;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Basket.Api.Services;

public sealed class ImportRetryService : IImportRetryService
{
    private const short MaxAttempts = 4;

    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(2)
    ];

    private readonly AppDbContext _db;
    private readonly IPriceImporter _importer;
    private readonly IProductMatcher _productMatcher;
    private readonly IPromoAnalyzer _promoAnalyzer;
    private readonly PriceSnapshotCache _snapshotCache;
    private readonly ILogger<ImportRetryService> _logger;

    public ImportRetryService(
        AppDbContext db,
        IPriceImporter importer,
        IProductMatcher productMatcher,
        IPromoAnalyzer promoAnalyzer,
        PriceSnapshotCache snapshotCache,
        ILogger<ImportRetryService> logger)
    {
        _db = db;
        _importer = importer;
        _productMatcher = productMatcher;
        _promoAnalyzer = promoAnalyzer;
        _snapshotCache = snapshotCache;
        _logger = logger;
    }

    public Task ExecuteAttemptAsync(DateOnly day, CancellationToken ct)
        => ExecuteAttemptCoreAsync(day, false, ct);

    public Task RetryIncompleteAsync(DateOnly day, CancellationToken ct)
        => ExecuteAttemptCoreAsync(day, true, ct);

    private async Task ExecuteAttemptCoreAsync(
        DateOnly day,
        bool allowIncomplete,
        CancellationToken ct)
    {
        var run = await _db.ImportRuns
            .SingleOrDefaultAsync(x => x.Day == day, ct);

        if (run is null)
        {
            if (allowIncomplete)
                return;

            run = new ImportRunEntity
            {
                Day = day,
                Status = ImportStatus.Pending,
                Attempts = 0,
                Rejected = "{}"
            };

            _db.ImportRuns.Add(run);
        }

        if (run.Status == ImportStatus.Success ||
            run.Status == ImportStatus.Failed ||
            (run.Status == ImportStatus.Incomplete && !allowIncomplete) ||
            (allowIncomplete && run.Status != ImportStatus.Incomplete))
        {
            return;
        }

        if (run.Attempts >= MaxAttempts)
        {
            run.Status = ImportStatus.Failed;
            run.NextAttemptAt = null;
            await _db.SaveChangesAsync(ct);
            return;
        }

        if (run.NextAttemptAt.HasValue &&
            run.NextAttemptAt.Value > DateTimeOffset.UtcNow)
        {
            return;
        }

        run.Attempts++;
        run.Status = ImportStatus.Pending;
        run.NextAttemptAt = null;
        run.Error = null;

        await _db.SaveChangesAsync(ct);

        var attempt = run.Attempts;

        _logger.LogInformation(
            "Starting import for {Day}. Attempt {Attempt}/{MaxAttempts}.",
            day, attempt, MaxAttempts);

        long importStartedAt = 0;
        var importCommitted = false;

        try
        {
            importStartedAt = Stopwatch.GetTimestamp();

            var result = await _importer.ImportDayAsync(day, ct);

            run.Status = result.Status;
            run.Chains = result.Chains;
            run.Stores = result.Stores;
            run.Rows = result.Rows;
            run.Rejected =
                System.Text.Json.JsonSerializer.Serialize(result.Rejected);
            run.StoresNoGeo = result.StoresNoGeo;
            run.Error = result.Error;
            run.NextAttemptAt = null;

            if (result.Status == ImportStatus.Failed)
            {
                ScheduleRetry(run, attempt);
            }
            else if (result.Status == ImportStatus.Incomplete)
            {
                ScheduleIncompleteRetry(run, attempt);
            }

            await _db.SaveChangesAsync(ct);

            importCommitted =
                result.Status is ImportStatus.Success or ImportStatus.Incomplete;

            _logger.LogInformation(
                "Import for {Day} finished with status {Status}.",
                day, run.Status);

            if (run.Status == ImportStatus.Incomplete &&
                run.NextAttemptAt.HasValue)
            {
                _logger.LogWarning(
                    "Import for {Day} is incomplete. Next retry scheduled at {NextAttemptAt}.",
                    day, run.NextAttemptAt.Value);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            run.Error = ex.Message;
            ScheduleRetry(run, attempt);
            await _db.SaveChangesAsync(ct);

            _logger.LogError(
                ex,
                "Import for {Day} failed on attempt {Attempt}/{MaxAttempts}.",
                day, attempt, MaxAttempts);

            return;
        }

        // Promotions are assessed before the snapshot refresh, which reads their classes (architecture 4.1.4).
        if (importCommitted)
            await AssessPromotionsAsync(day, ct);

        // Snapshot refresh is deliberately outside the import retry block.
        if (importCommitted)
            await RefreshSnapshotAsync(day, importStartedAt, ct);

        // Matching failure must not invalidate an already committed import.
        if (importCommitted)
            await RunProductMatchingAsync(day, ct);
    }

    private async Task RefreshSnapshotAsync(
        DateOnly day,
        long importStartedAt,
        CancellationToken ct)
    {
        try
        {
            await _snapshotCache.ReloadAsync(ct, () =>
            {
                var elapsed = Stopwatch.GetElapsedTime(importStartedAt);

                _logger.LogInformation(
                    "NFR-02: Import-to-snapshot time for {Day}: " +
                    "{ElapsedSeconds:F2}s. Target: 600s. Within target: {WithinTarget}.",
                    day,
                    elapsed.TotalSeconds,
                    elapsed <= TimeSpan.FromMinutes(10));
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Snapshot refresh failed after committed import for {Day}.",
                day);
        }
    }

    private async Task AssessPromotionsAsync(
        DateOnly day,
        CancellationToken ct)
    {
        try
        {
            var count = await _promoAnalyzer.AssessDayAsync(day, ct);

            _logger.LogInformation(
                "Assessed {Count} promotions for {Day}.",
                count, day);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // An assessment failure must not invalidate an already committed import.
            _logger.LogError(
                ex,
                "Promotion assessment failed after import for {Day}. " +
                "The imported prices remain committed.",
                day);
        }
    }

    private async Task RunProductMatchingAsync(
        DateOnly day,
        CancellationToken ct)
    {
        try
        {
            await _productMatcher.MatchNewProductsAsync(day, ct);

            _logger.LogInformation(
                "Product matching for {Day} finished successfully.",
                day);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Product matching failed after import for {Day}. " +
                "The imported prices remain committed.",
                day);
        }
    }

    private static void ScheduleRetry(
        ImportRunEntity run,
        short attempt)
    {
        if (attempt >= MaxAttempts)
        {
            run.Status = ImportStatus.Failed;
            run.NextAttemptAt = null;
            return;
        }

        run.Status = ImportStatus.Pending;
        run.NextAttemptAt =
            DateTimeOffset.UtcNow + RetryDelays[attempt - 1];
    }

    private static void ScheduleIncompleteRetry(
        ImportRunEntity run,
        short attempt)
    {
        if (attempt >= MaxAttempts)
        {
            run.Status = ImportStatus.Failed;
            run.NextAttemptAt = null;
            return;
        }

        // Keep Incomplete status so the worker can route
        // the next attempt through RetryIncompleteAsync.
        run.Status = ImportStatus.Incomplete;
        run.NextAttemptAt =
            DateTimeOffset.UtcNow + RetryDelays[attempt - 1];
    }
}
