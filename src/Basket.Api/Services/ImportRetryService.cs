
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
        => ExecuteAttemptCoreAsync(day, AttemptKind.Yesterday, ct);

    public Task ImportMissedDayAsync(DateOnly day, CancellationToken ct)
        => ExecuteAttemptCoreAsync(day, AttemptKind.MissedDay, ct);

    public Task RetryIncompleteAsync(DateOnly day, CancellationToken ct)
        => ExecuteAttemptCoreAsync(day, AttemptKind.IncompleteRetry, ct);

    private enum AttemptKind
    {
        Yesterday,
        MissedDay,
        IncompleteRetry
    }

    private async Task ExecuteAttemptCoreAsync(
    DateOnly day,
    AttemptKind kind,
    CancellationToken ct)
    {
        var run = await _db.ImportRuns
            .SingleOrDefaultAsync(x => x.Day == day, ct);

        if (kind == AttemptKind.IncompleteRetry)
        {
            if (run is null || run.Status != ImportStatus.Incomplete)
                return;
        }
        else
        {
            if (run is null)
            {
                run = new ImportRunEntity
                {
                    Day = day,
                    Status = ImportStatus.Pending,
                    Attempts = 0,
                    Rejected = "{}"
                };

                _db.ImportRuns.Add(run);
            }

            // Success, Incomplete and Failed are final statuses for normal imports.
            if (run.Status != ImportStatus.Pending)
                return;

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
            run.NextAttemptAt = null;
            run.Error = null;

            await _db.SaveChangesAsync(ct);
        }

        var attempt = run.Attempts;

        _logger.LogInformation(
            "Starting import for {Day} ({Kind}). Attempt {Attempt}/{MaxAttempts}.",
            day, kind, attempt, MaxAttempts);

        long importStartedAt = 0;
        var importCommitted = false;

        try
        {
            importStartedAt = Stopwatch.GetTimestamp();

            var result = await _importer.ImportDayAsync(day, ct);

            if (result.Status == ImportStatus.Failed)
            {
                await RecordFailureAsync(
                    run,
                    kind,
                    attempt,
                    isMissingOrCorrupt: true,
                    result.Error,
                    ct);

                return;
            }

            run.Status = result.Status;
            run.Chains = result.Chains;
            run.Stores = result.Stores;
            run.Rows = result.Rows;
            run.Rejected =
                System.Text.Json.JsonSerializer.Serialize(result.Rejected);
            run.StoresNoGeo = result.StoresNoGeo;
            run.Error = result.Error;
            run.NextAttemptAt = null;

            await _db.SaveChangesAsync(ct);

            importCommitted = true;

            _logger.LogInformation(
                "Import for {Day} finished with status {Status}.",
                day, run.Status);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Import for {Day} failed on attempt {Attempt}/{MaxAttempts}.",
                day, attempt, MaxAttempts);

            await RecordFailureAsync(
                run,
                kind,
                attempt,
                IsMissingOrCorrupt(ex),
                ex.Message,
                ct);

            return;
        }

        // Matching runs first because it fills CanonicalId, Qty and Unit.
        if (importCommitted)
            await RunProductMatchingAsync(day, ct);

        // Promotion assessment must finish before snapshot refresh.
        if (importCommitted)
            await AssessPromotionsAsync(day, ct);

        // Snapshot refresh remains outside the import retry block.
        if (importCommitted)
            await RefreshSnapshotAsync(day, importStartedAt, ct);
    }
    private static bool IsMissingOrCorrupt(Exception ex)
        => ex is InvalidDataException
           || ex is HttpRequestException
           {
               StatusCode: System.Net.HttpStatusCode.NotFound
           };

    private async Task RecordFailureAsync(
        ImportRunEntity run,
        AttemptKind kind,
        short attempt,
        bool isMissingOrCorrupt,
        string? error,
        CancellationToken ct)
    {
        switch (kind)
        {
            case AttemptKind.IncompleteRetry:
                run.Status = ImportStatus.Incomplete;
                run.NextAttemptAt = null;
                run.Error = error;
                break;

            case AttemptKind.MissedDay when isMissingOrCorrupt:
                run.Status = ImportStatus.Failed;
                run.NextAttemptAt = null;
                run.Error = error;
                break;

            case AttemptKind.MissedDay:
                _db.ImportRuns.Remove(run);
                break;

            default:
                run.Error = error;
                ScheduleRetry(run, attempt);
                break;
        }

        await _db.SaveChangesAsync(ct);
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
