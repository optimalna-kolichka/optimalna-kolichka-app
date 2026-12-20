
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

        // 1. Due retries of days that wait for their next attempt (FR-03).
        List<DateOnly> dueRetries;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            dueRetries = await db.ImportRuns
                .AsNoTracking()
                .Where(x =>
                    x.Status == ImportStatus.Pending &&
                    (x.NextAttemptAt == null || x.NextAttemptAt <= utcNow))
                .OrderBy(x => x.Day)
                .Select(x => x.Day)
                .ToListAsync(ct);
        }

        foreach (var day in dueRetries)
        {
            ct.ThrowIfCancellationRequested();

            _logger.LogInformation("Retrying import for {Day}.", day);

            await ExecuteDayAsync(day, isYesterday: true, ct);
        }

        // 2. Do not start catch-up before the configured local time.
        if (TimeOnly.FromDateTime(localNow.DateTime) < startTime)
            return;

        // 3. FR-01: missed days after the latest day with a final status
        // (Success, Incomplete or Failed), at most 38 days back.
        var latestFinal = await GetLatestFinalDayAsync(ct);

        var catchUpStart = latestFinal.HasValue && latestFinal.Value >= firstDay
            ? latestFinal.Value.AddDays(1)
            : firstDay;

        // 4. Days are imported only in order.
        for (var day = catchUpStart; day <= yesterday; day = day.AddDays(1))
        {
            ct.ThrowIfCancellationRequested();

            if (await GetImportStatusAsync(day, ct) == ImportStatus.Pending)
            {
                _logger.LogInformation(
                    "Catch-up paused at {Day}: waiting for its next retry.", day);
                return;
            }

            _logger.LogInformation("Starting catch-up import for {Day}.", day);

            await ExecuteDayAsync(day, isYesterday: day == yesterday, ct);

            var status = await GetImportStatusAsync(day, ct);

            // No record: network error or timeout on a missed day.
            // Pending: the previous day waits for a retry.
            if (status is null or ImportStatus.Pending)
            {
                _logger.LogWarning(
                    "Catch-up stopped at {Day}: status is {Status}. It continues on the next run.",
                    day,
                    status?.ToString() ?? "not recorded");

                return;
            }
        }
    }

    private async Task ExecuteDayAsync(
        DateOnly day,
        bool isYesterday,
        CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var retryService =
            scope.ServiceProvider.GetRequiredService<IImportRetryService>();

        if (isYesterday)
        {
            await retryService.ExecuteAttemptAsync(day, ct);
        }
        else
        {
            await retryService.ImportMissedDayAsync(day, ct);
        }
    }

    private async Task<DateOnly?> GetLatestFinalDayAsync(
        CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.ImportRuns
            .AsNoTracking()
            .Where(x => x.Status != ImportStatus.Pending)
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
}
