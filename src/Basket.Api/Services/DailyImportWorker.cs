
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Basket.Api.Services;

public sealed class DailyImportWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DailyImportWorker> _logger;
    private readonly TimeZoneInfo _timeZone;
    private readonly TimeProvider _timeProvider;

    public DailyImportWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<DailyImportWorker> logger,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
        _timeProvider = timeProvider;

        var timeZoneId = configuration["Import:TimeZone"] ?? "Europe/Sofia";
        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue<bool>("Import:Enabled"))
        {
            _logger.LogInformation("Daily import is disabled.");
            return;
        }

        if (!TimeOnly.TryParse(_configuration["Import:StartTime"], out var startTime))
            throw new InvalidOperationException("Invalid Import:StartTime configuration.");

        _logger.LogInformation(
            "Daily import worker started. Start time: {StartTime}.",
            startTime);

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));

        do
        {
            try
            {
                await ProcessImportsAsync(startTime, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in daily import worker.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task ProcessImportsAsync(TimeOnly startTime, CancellationToken ct)
    {
        var utcNow = _timeProvider.GetUtcNow();
        var localNow = TimeZoneInfo.ConvertTime(utcNow, _timeZone);

        var yesterday = DateOnly.FromDateTime(localNow.DateTime).AddDays(-1);
        var firstDay = yesterday.AddDays(-37);

        // 1. Find due Pending and Incomplete imports.
        List<(DateOnly Day, ImportStatus Status)> dueRetries;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var runs = await db.ImportRuns
                .AsNoTracking()
                .Where(x =>
                    (x.Status == ImportStatus.Pending ||
                     x.Status == ImportStatus.Incomplete) &&
                    (x.NextAttemptAt == null || x.NextAttemptAt <= utcNow))
                .OrderBy(x => x.Day)
                .Select(x => new { x.Day, x.Status })
                .ToListAsync(ct);

            dueRetries = runs
                .Select(x => (x.Day, x.Status))
                .ToList();
        }

        // 2. Retry each day using the correct retry method.
        foreach (var retry in dueRetries)
        {
            ct.ThrowIfCancellationRequested();

            var latestSuccessfulDay = await GetLatestSuccessfulDayAsync(ct);

            if (latestSuccessfulDay.HasValue &&
                retry.Day <= latestSuccessfulDay.Value)
            {
                _logger.LogInformation(
                    "Skipping retry for {Day}: latest successful import is {LatestSuccessfulDay}.",
                    retry.Day,
                    latestSuccessfulDay.Value);

                continue;
            }

            _logger.LogInformation(
                "Retrying {Day}. Previous status: {Status}.",
                retry.Day,
                retry.Status);

            await ExecuteDayAsync(
                retry.Day,
                retry.Status == ImportStatus.Incomplete,
                ct);

            var updatedStatus = await GetImportStatusAsync(retry.Day, ct);

            if (updatedStatus.HasValue &&
                updatedStatus.Value != ImportStatus.Success)
            {
                _logger.LogWarning(
                    "Import for {Day} is still {Status}. " +
                    "Catch-up is paused to prevent importing newer days first.",
                    retry.Day,
                    updatedStatus);

                return;
            }
        }

        // 3. Do not start catch-up before the configured local time.
        if (TimeOnly.FromDateTime(localNow.DateTime) < startTime)
            return;

        // 4. Recalculate the latest successful day after retries.
        var latestSuccessful = await GetLatestSuccessfulDayAsync(ct);

        var catchUpStart = firstDay;

        if (latestSuccessful.HasValue &&
            latestSuccessful.Value >= firstDay)
        {
            catchUpStart = latestSuccessful.Value.AddDays(1);
        }

        // 5. If an unresolved import exists in the catch-up range,
        // wait for its retry instead of skipping over it.
        var blocker = await GetFirstBlockingImportAsync(
            catchUpStart,
            yesterday,
            ct);

        if (blocker.HasValue)
        {
            _logger.LogInformation(
                "Catch-up paused at {Day}: import status is {Status}. " +
                "Waiting for its next retry.",
                blocker.Value.Day,
                blocker.Value.Status);

            return;
        }

        // 6. Import missing days sequentially.
        for (var day = catchUpStart; day <= yesterday; day = day.AddDays(1))
        {
            ct.ThrowIfCancellationRequested();

            _logger.LogInformation(
                "Starting catch-up import for {Day}.",
                day);

            await ExecuteDayAsync(day, false, ct);

            var status = await GetImportStatusAsync(day, ct);

            if (status.HasValue &&
                status.Value != ImportStatus.Success)
            {
                _logger.LogWarning(
                    "Catch-up stopped at {Day}: import status is {Status}. " +
                    "The next day will not be imported until this day succeeds.",
                    day,
                    status);

                return;
            }
        }
    }

    private async Task ExecuteDayAsync(
        DateOnly day,
        bool retryIncomplete,
        CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var retryService =
            scope.ServiceProvider.GetRequiredService<IImportRetryService>();

        if (retryIncomplete)
        {
            await retryService.RetryIncompleteAsync(day, ct);
        }
        else
        {
            await retryService.ExecuteAttemptAsync(day, ct);
        }
    }

    private async Task<DateOnly?> GetLatestSuccessfulDayAsync(
        CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.ImportRuns
            .AsNoTracking()
            .Where(x => x.Status == ImportStatus.Success)
            .MaxAsync(x => (DateOnly?)x.Day, ct);
    }

    private async Task<ImportStatus?> GetImportStatusAsync(
        DateOnly day,
        CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.ImportRuns
            .AsNoTracking()
            .Where(x => x.Day == day)
            .Select(x => (ImportStatus?)x.Status)
            .SingleOrDefaultAsync(ct);
    }

    private async Task<(DateOnly Day, ImportStatus Status)?>
        GetFirstBlockingImportAsync(
            DateOnly fromDay,
            DateOnly toDay,
            CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var blocker = await db.ImportRuns
            .AsNoTracking()
            .Where(x =>
                x.Day >= fromDay &&
                x.Day <= toDay &&
                x.Status != ImportStatus.Success)
            .OrderBy(x => x.Day)
            .Select(x => new { x.Day, x.Status })
            .FirstOrDefaultAsync(ct);

        return blocker is null
            ? null
            : (blocker.Day, blocker.Status);
    }
}
