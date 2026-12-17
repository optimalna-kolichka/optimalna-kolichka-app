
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
    private readonly ILogger<ImportRetryService> _logger;

    public ImportRetryService(
        AppDbContext db,
        IPriceImporter importer,
        ILogger<ImportRetryService> logger)
    {
        _db = db;
        _importer = importer;
        _logger = logger;
    }

    public Task ExecuteAttemptAsync(DateOnly day, CancellationToken ct)
    {
        return ExecuteAttemptCoreAsync(day, false, ct);
    }

    public Task RetryIncompleteAsync(DateOnly day, CancellationToken ct)
    {
        return ExecuteAttemptCoreAsync(day, true, ct);
    }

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

        try
        {
            var result = await _importer.ImportDayAsync(day, ct);

            run.Status = result.Status;
            run.Chains = result.Chains;
            run.Stores = result.Stores;
            run.Rows = result.Rows;
            run.Rejected = System.Text.Json.JsonSerializer.Serialize(result.Rejected);
            run.StoresNoGeo = result.StoresNoGeo;
            run.Error = result.Error;
            run.NextAttemptAt = null;

            if (result.Status == ImportStatus.Failed)
                ScheduleRetry(run, attempt);

            await _db.SaveChangesAsync(ct);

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
            run.Error = ex.Message;
            ScheduleRetry(run, attempt);
            await _db.SaveChangesAsync(ct);

            _logger.LogError(
                ex,
                "Import for {Day} failed on attempt {Attempt}/{MaxAttempts}.",
                day, attempt, MaxAttempts);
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
}
