
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Basket.Api.Services;

public sealed class DailyImportWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DailyImportWorker> _logger;

    private readonly TimeZoneInfo _timeZone;

    public DailyImportWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<DailyImportWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;

        var timeZoneId =
            configuration["Import:TimeZone"] ?? "Europe/Sofia";

        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue<bool>("Import:Enabled"))
        {
            _logger.LogInformation("Daily import is disabled.");
            return;
        }

        if (!TimeOnly.TryParse(
                _configuration["Import:StartTime"],
                out var startTime))
        {
            throw new InvalidOperationException(
                "Invalid Import:StartTime configuration.");
        }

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
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Unexpected error in daily import worker.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ProcessImportsAsync(
        TimeOnly startTime,
        CancellationToken ct)
    {
        var utcNow = DateTimeOffset.UtcNow;
        var localNow = TimeZoneInfo.ConvertTime(utcNow, _timeZone);

        // First process retries whose scheduled time has arrived.
        List<DateOnly> dueRetries;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            dueRetries = await db.ImportRuns
                .AsNoTracking()
               .Where(x =>
    x.Status == Basket.Domain.Models.ImportStatus.Pending &&
    (x.NextAttemptAt == null ||
     x.NextAttemptAt <= utcNow))
                .OrderBy(x => x.Day)
                .Select(x => x.Day)
                .ToListAsync(ct);
        }

        foreach (var day in dueRetries)
        {
            await ExecuteDayAsync(day, ct);
        }

        // Daily imports and catch-up start only after configured local time.
        if (TimeOnly.FromDateTime(localNow.DateTime) < startTime)
            return;

        var yesterday = DateOnly
            .FromDateTime(localNow.DateTime)
            .AddDays(-1);

        DateOnly? latestDay;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            latestDay = await db.ImportRuns
                .MaxAsync(x => (DateOnly?)x.Day, ct);
        }

        // If this is the first run, import only yesterday.
        var firstDay = latestDay?.AddDays(1) ?? yesterday;

        if (firstDay > yesterday)
            return;

        for (var day = firstDay; day <= yesterday; day = day.AddDays(1))
        {
            ct.ThrowIfCancellationRequested();

            await ExecuteDayAsync(day, ct);
        }
    }

    private async Task ExecuteDayAsync(
        DateOnly day,
        CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var retryService = scope.ServiceProvider
            .GetRequiredService<ImportRetryService>();

        await retryService.ExecuteAttemptAsync(day, ct);
    }
}
