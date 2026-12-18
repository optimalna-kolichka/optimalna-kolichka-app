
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

        DateOnly? latestSuccessfulDay;
        List<DateOnly> dueRetries;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            latestSuccessfulDay = await db.ImportRuns
                .AsNoTracking()
                .Where(x => x.Status == ImportStatus.Success)
                .MaxAsync(x => (DateOnly?)x.Day, ct);

            dueRetries = await db.ImportRuns
                .AsNoTracking()
                .Where(x =>
                    x.Status == ImportStatus.Pending &&
                    (x.NextAttemptAt == null || x.NextAttemptAt <= utcNow))
                .OrderBy(x => x.Day)
                .Select(x => x.Day)
                .ToListAsync(ct);
        }

        // Retry samo za dane posle poslednjeg uspešnog importa.
        foreach (var day in dueRetries)
        {
            if (latestSuccessfulDay.HasValue &&
                day <= latestSuccessfulDay.Value)
            {
                _logger.LogInformation(
                    "Skipping retry for {Day}: latest successful import is {LatestSuccessfulDay}.",
                    day,
                    latestSuccessfulDay.Value);

                continue;
            }

            await ExecuteDayAsync(day, ct);
        }

        if (TimeOnly.FromDateTime(localNow.DateTime) < startTime)
            return;

        var yesterday = DateOnly.FromDateTime(localNow.DateTime).AddDays(-1);
        var firstDay = yesterday.AddDays(-37);

        var catchUpStart = firstDay;

        if (latestSuccessfulDay.HasValue &&
            latestSuccessfulDay.Value >= firstDay)
        {
            catchUpStart = latestSuccessfulDay.Value.AddDays(1);
        }

        List<DateOnly> existingDays;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            existingDays = await db.ImportRuns
                .AsNoTracking()
                .Where(x => x.Day >= catchUpStart && x.Day <= yesterday)
                .Select(x => x.Day)
                .ToListAsync(ct);
        }

        var existingDaysSet = existingDays.ToHashSet();

        for (var day = catchUpStart; day <= yesterday; day = day.AddDays(1))
        {
            ct.ThrowIfCancellationRequested();

            if (existingDaysSet.Contains(day))
                continue;

            _logger.LogInformation(
                "Starting catch-up import for {Day}.",
                day);

            await ExecuteDayAsync(day, ct);
        }
    }



    private async Task ExecuteDayAsync(DateOnly day, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var retryService =
            scope.ServiceProvider.GetRequiredService<IImportRetryService>();

        await retryService.ExecuteAttemptAsync(day, ct);
    }
}
