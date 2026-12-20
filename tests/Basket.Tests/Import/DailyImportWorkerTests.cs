
using Basket.Api.Services;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Import;

public sealed class DailyImportWorkerTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres =
        new PostgreSqlBuilder("postgres:16-alpine").Build();

    private AppDbContext _db = null!;
    private ServiceProvider _serviceProvider = null!;
    private IServiceScope _dbScope = null!;
    private FakeImportRetryService _retryService = null!;
    private TestTimeProvider _timeProvider = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        var services = new ServiceCollection();

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(_postgres.GetConnectionString()));

        _retryService = new FakeImportRetryService();
        services.AddScoped<IImportRetryService>(_ => _retryService);

        _serviceProvider = services.BuildServiceProvider();
        _retryService.Services = _serviceProvider;

        _dbScope = _serviceProvider.CreateScope();
        _db = _dbScope.ServiceProvider.GetRequiredService<AppDbContext>();

        await _db.Database.MigrateAsync();

        _timeProvider = new TestTimeProvider(
            new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero));
    }

    public async Task DisposeAsync()
    {
        _dbScope.Dispose();
        await _serviceProvider.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private DailyImportWorker CreateWorker()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Import:Enabled"] = "true",
                ["Import:StartTime"] = "00:30",
                ["Import:TimeZone"] = "Europe/Sofia"
            })
            .Build();

        return new DailyImportWorker(
            _serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            configuration,
            NullLogger<DailyImportWorker>.Instance,
            _timeProvider);
    }

    [Fact]
    public async Task ProcessImportsAsync_ShouldImportAllMissingDaysFromLast38Days()
    {
        var worker = CreateWorker();

        await worker.ProcessImportsAsync(
            new TimeOnly(0, 30),
            CancellationToken.None);

        Assert.Equal(38, _retryService.ExecutedDays.Count);

        var yesterday = new DateOnly(2026, 12, 15);
        var firstDay = yesterday.AddDays(-37);

        Assert.Contains(firstDay, _retryService.ExecutedDays);
        Assert.Contains(yesterday, _retryService.ExecutedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_ShouldOnlyImportDaysAfterLatestSuccessfulDay()
    {
        var yesterday = new DateOnly(2026, 12, 15);
        var firstDay = yesterday.AddDays(-37);
        var existingDay = firstDay.AddDays(5);

        _db.ImportRuns.Add(new ImportRunEntity
        {
            Day = existingDay,
            Status = ImportStatus.Success,
            Attempts = 1,
            Rejected = "{}"
        });

        await _db.SaveChangesAsync();

        var worker = CreateWorker();

        await worker.ProcessImportsAsync(
            new TimeOnly(0, 30),
            CancellationToken.None);

        Assert.Equal(32, _retryService.ExecutedDays.Count);
        Assert.DoesNotContain(existingDay, _retryService.ExecutedDays);
        Assert.DoesNotContain(firstDay, _retryService.ExecutedDays);
        Assert.Contains(existingDay.AddDays(1), _retryService.ExecutedDays);
        Assert.Contains(yesterday, _retryService.ExecutedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_ShouldExecuteOnlyDuePendingRetries()
    {
        var dueDay = new DateOnly(2026, 10, 1);
        var futureDay = new DateOnly(2026, 10, 2);

        _db.ImportRuns.AddRange(
            new ImportRunEntity
            {
                Day = dueDay,
                Status = ImportStatus.Pending,
                Attempts = 1,
                NextAttemptAt = _timeProvider.GetUtcNow().AddMinutes(-1),
                Rejected = "{}"
            },
            new ImportRunEntity
            {
                Day = futureDay,
                Status = ImportStatus.Pending,
                Attempts = 1,
                NextAttemptAt = _timeProvider.GetUtcNow().AddHours(2),
                Rejected = "{}"
            });

        await _db.SaveChangesAsync();

        var worker = CreateWorker();

        await worker.ProcessImportsAsync(
            new TimeOnly(0, 30),
            CancellationToken.None);

        Assert.Contains(dueDay, _retryService.ExecutedDays);
        Assert.DoesNotContain(futureDay, _retryService.ExecutedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_ShouldNotStartCatchUpBeforeConfiguredTime()
    {
        _timeProvider = new TestTimeProvider(
            new DateTimeOffset(2026, 12, 16, 20, 0, 0, TimeSpan.Zero));

        var worker = CreateWorker();

        await worker.ProcessImportsAsync(
            new TimeOnly(23, 0),
            CancellationToken.None);

        Assert.Empty(_retryService.ExecutedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_ShouldOnlyFillGapsAfterLatestSuccessfulDay()
    {
        var yesterday = new DateOnly(2026, 12, 15);
        var firstDay = yesterday.AddDays(-37);

        var firstExistingDay = firstDay.AddDays(3);
        var secondExistingDay = firstDay.AddDays(15);

        _db.ImportRuns.AddRange(
            new ImportRunEntity
            {
                Day = firstExistingDay,
                Status = ImportStatus.Success,
                Attempts = 1,
                Rejected = "{}"
            },
            new ImportRunEntity
            {
                Day = secondExistingDay,
                Status = ImportStatus.Success,
                Attempts = 1,
                Rejected = "{}"
            });

        await _db.SaveChangesAsync();

        var worker = CreateWorker();

        await worker.ProcessImportsAsync(
            new TimeOnly(0, 30),
            CancellationToken.None);

        Assert.Equal(22, _retryService.ExecutedDays.Count);

        Assert.DoesNotContain(firstExistingDay, _retryService.ExecutedDays);
        Assert.DoesNotContain(secondExistingDay, _retryService.ExecutedDays);
        Assert.DoesNotContain(firstDay, _retryService.ExecutedDays);

        Assert.Contains(secondExistingDay.AddDays(1), _retryService.ExecutedDays);
        Assert.Contains(yesterday, _retryService.ExecutedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_ShouldNotRunWhenImportIsDisabled()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Import:Enabled"] = "false",
                ["Import:StartTime"] = "00:30",
                ["Import:TimeZone"] = "Europe/Sofia"
            })
            .Build();

        var worker = new DailyImportWorker(
            _serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            configuration,
            NullLogger<DailyImportWorker>.Instance,
            _timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await worker.StopAsync(CancellationToken.None);

        Assert.Empty(_retryService.ExecutedDays);
    }
    [Fact]
    public async Task ProcessImportsAsync_ShouldExecuteDuePendingRetriesEvenBeforeLatestSuccessfulDay()
    {
        var oldDay = new DateOnly(2026, 12, 13);
        var latestSuccessfulDay = new DateOnly(2026, 12, 14);
        var nextDay = new DateOnly(2026, 12, 15);

        _db.ImportRuns.AddRange(
            new ImportRunEntity
            {
                Day = oldDay,
                Status = ImportStatus.Pending,
                Attempts = 2,
                NextAttemptAt = _timeProvider.GetUtcNow().AddMinutes(-1),
                Rejected = "{}"
            },
            new ImportRunEntity
            {
                Day = latestSuccessfulDay,
                Status = ImportStatus.Success,
                Attempts = 1,
                Rejected = "{}"
            },
            new ImportRunEntity
            {
                Day = nextDay,
                Status = ImportStatus.Pending,
                Attempts = 1,
                NextAttemptAt = _timeProvider.GetUtcNow().AddMinutes(-1),
                Rejected = "{}"
            });

        await _db.SaveChangesAsync();

        var worker = CreateWorker();

        await worker.ProcessImportsAsync(
            new TimeOnly(0, 30),
            CancellationToken.None);

        Assert.Contains(oldDay, _retryService.ExecutedDays);
        Assert.Contains(nextDay, _retryService.ExecutedDays);
        Assert.Equal(2, _retryService.ExecutedDays.Count);
    }

    [Fact]
    public async Task ProcessImportsAsync_OlderDaysAreImportedOnceAndYesterdayWithRetries()
    {
        await CreateWorker().ProcessImportsAsync(new TimeOnly(0, 30), CancellationToken.None);

        var yesterday = new DateOnly(2026, 12, 15);
        Assert.Equal([yesterday], _retryService.AttemptDays);
        Assert.Equal(37, _retryService.MissedDays.Count);
        Assert.DoesNotContain(yesterday, _retryService.MissedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_FailedDayDoesNotBlockLaterDays()
    {
        var yesterday = new DateOnly(2026, 12, 15);
        _db.ImportRuns.Add(new ImportRunEntity
        {
            Day = yesterday.AddDays(-3), Status = ImportStatus.Failed, Attempts = 4, Rejected = "{}",
        });
        await _db.SaveChangesAsync();

        await CreateWorker().ProcessImportsAsync(new TimeOnly(0, 30), CancellationToken.None);

        Assert.Equal([yesterday.AddDays(-2), yesterday.AddDays(-1), yesterday], _retryService.ExecutedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_IncompleteDayIsFinalAndDoesNotBlockLaterDays()
    {
        var yesterday = new DateOnly(2026, 12, 15);
        _db.ImportRuns.Add(new ImportRunEntity
        {
            Day = yesterday.AddDays(-1), Status = ImportStatus.Incomplete, Attempts = 1, Rejected = "{}",
        });
        await _db.SaveChangesAsync();

        await CreateWorker().ProcessImportsAsync(new TimeOnly(0, 30), CancellationToken.None);

        Assert.Equal([yesterday], _retryService.ExecutedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_ContinuesAfterMissedDayIsFailed()
    {
        var yesterday = new DateOnly(2026, 12, 15);
        var firstDay = yesterday.AddDays(-37);
        _retryService.Outcomes[firstDay.AddDays(1)] = ImportStatus.Failed;

        await CreateWorker().ProcessImportsAsync(new TimeOnly(0, 30), CancellationToken.None);

        Assert.Equal(38, _retryService.ExecutedDays.Count);
    }

    [Fact]
    public async Task ProcessImportsAsync_StopsWhenMissedDayIsLeftUnmarked()
    {
        var yesterday = new DateOnly(2026, 12, 15);
        var firstDay = yesterday.AddDays(-37);
        _retryService.Outcomes[firstDay.AddDays(1)] = null;

        await CreateWorker().ProcessImportsAsync(new TimeOnly(0, 30), CancellationToken.None);

        Assert.Equal([firstDay, firstDay.AddDays(1)], _retryService.ExecutedDays);
    }

    [Fact]
    public async Task ProcessImportsAsync_WaitsWhileYesterdayIsPending()
    {
        var yesterday = new DateOnly(2026, 12, 15);
        _db.ImportRuns.AddRange(
            new ImportRunEntity { Day = yesterday.AddDays(-1), Status = ImportStatus.Success, Attempts = 1, Rejected = "{}" },
            new ImportRunEntity
            {
                Day = yesterday, Status = ImportStatus.Pending, Attempts = 1, Rejected = "{}",
                NextAttemptAt = _timeProvider.GetUtcNow().AddHours(1),
            });
        await _db.SaveChangesAsync();

        await CreateWorker().ProcessImportsAsync(new TimeOnly(0, 30), CancellationToken.None);

        Assert.Empty(_retryService.ExecutedDays);
    }

    /// <summary>Записва статуса на деня като истинската услуга; null значи, че денят остава без запис.</summary>
    private sealed class FakeImportRetryService : IImportRetryService
    {
        public IServiceProvider Services { get; set; } = null!;
        public List<DateOnly> ExecutedDays { get; } = [];
        public List<DateOnly> MissedDays { get; } = [];
        public List<DateOnly> AttemptDays { get; } = [];
        public Dictionary<DateOnly, ImportStatus?> Outcomes { get; } = [];

        public Task ExecuteAttemptAsync(DateOnly day, CancellationToken ct)
        {
            AttemptDays.Add(day);
            return RecordAsync(day);
        }

        public Task ImportMissedDayAsync(DateOnly day, CancellationToken ct)
        {
            MissedDays.Add(day);
            return RecordAsync(day);
        }

        public Task RetryIncompleteAsync(DateOnly day, CancellationToken ct)
        {
            return Task.CompletedTask;
        }

        private async Task RecordAsync(DateOnly day)
        {
            ExecutedDays.Add(day);
            var status = Outcomes.TryGetValue(day, out var outcome) ? outcome : ImportStatus.Success;
            if (status is null)
                return;

            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var run = await db.ImportRuns.SingleOrDefaultAsync(x => x.Day == day);
            if (run is null)
                db.ImportRuns.Add(run = new ImportRunEntity { Day = day, Rejected = "{}" });
            run.Status = status.Value;
            run.NextAttemptAt = status == ImportStatus.Pending ? DateTimeOffset.UtcNow.AddHours(2) : null;
            await db.SaveChangesAsync();
        }
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
