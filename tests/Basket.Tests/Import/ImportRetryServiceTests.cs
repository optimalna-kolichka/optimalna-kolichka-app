
using Basket.Api.Services;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Domain.Snapshot;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Import;

public sealed class ImportRetryServiceTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres =
        new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("basket_retry_tests")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();

    private string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _postgres.DisposeAsync();
    }

    private AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new AppDbContext(options);
    }

    private static ImportRetryService CreateService(
        AppDbContext db,
        Mock<IPriceImporter> importer,
        Mock<IProductMatcher>? matcher = null,
        Mock<IPriceSnapshotSource>? snapshotSource = null,
        Mock<IPromoAnalyzer>? promoAnalyzer = null)
    {
        snapshotSource ??= new Mock<IPriceSnapshotSource>();

        snapshotSource
            .Setup(x => x.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PriceSnapshot.Empty);

        var snapshotCache = new PriceSnapshotCache(snapshotSource.Object);

        return new ImportRetryService(
            db,
            importer.Object,
            matcher?.Object ?? Mock.Of<IProductMatcher>(),
            promoAnalyzer?.Object ?? Mock.Of<IPromoAnalyzer>(),
            snapshotCache,
            Mock.Of<ILogger<ImportRetryService>>());
    }

    private static ImportResult CreateResult(
        DateOnly day,
        ImportStatus status,
        string? error = null)
    {
        return new ImportResult(
            day,
            status,
            0,
            1,
            1,
            10,
            new Dictionary<string, int>(),
            0,
            error);
    }

    [Theory]
    [InlineData(ImportStatus.Success)]
    public async Task Terminal_result_does_not_schedule_retry(
        ImportStatus status)
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();
        var matcher = new Mock<IProductMatcher>();
        var snapshotSource = new Mock<IPriceSnapshotSource>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(day, status));

        matcher
            .Setup(x => x.MatchNewProductsAsync(
                day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MatchRunSummary(0, 0, 0, 0));

        snapshotSource
            .Setup(x => x.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PriceSnapshot.Empty);

        await using var db = CreateDbContext();

        var service = CreateService(db, importer, matcher, snapshotSource);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);

        Assert.Equal(status, run.Status);
        Assert.Equal((short)1, run.Attempts);
        Assert.Null(run.NextAttemptAt);

        snapshotSource.Verify(
            x => x.LoadAsync(It.IsAny<CancellationToken>()),
            Times.Once);

        matcher.Verify(
            x => x.MatchNewProductsAsync(day, It.IsAny<CancellationToken>()),
            Times.Once);
    }
    [Fact]
    public async Task Incomplete_result_schedules_retry_after_two_hours()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();
        var matcher = new Mock<IProductMatcher>();
        var snapshotSource = new Mock<IPriceSnapshotSource>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(day, ImportStatus.Incomplete));

        matcher
            .Setup(x => x.MatchNewProductsAsync(
                day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MatchRunSummary(0, 0, 0, 0));

        snapshotSource
            .Setup(x => x.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PriceSnapshot.Empty);

        await using var db = CreateDbContext();

        var service = CreateService(db, importer, matcher, snapshotSource);

        var before = DateTimeOffset.UtcNow;

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var after = DateTimeOffset.UtcNow;

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);

        Assert.Equal(ImportStatus.Incomplete, run.Status);
        Assert.Equal((short)1, run.Attempts);
        Assert.NotNull(run.NextAttemptAt);

        Assert.InRange(
            run.NextAttemptAt!.Value,
            before.AddHours(2),
            after.AddHours(2));
    }

    [Fact]
    public async Task Failed_import_does_not_refresh_snapshot_or_run_product_matching()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();
        var matcher = new Mock<IProductMatcher>();
        var snapshotSource = new Mock<IPriceSnapshotSource>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(day, ImportStatus.Failed, "Import failed"));

        await using var db = CreateDbContext();

        var service = CreateService(db, importer, matcher, snapshotSource);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        snapshotSource.Verify(
            x => x.LoadAsync(It.IsAny<CancellationToken>()),
            Times.Never);

        matcher.Verify(
            x => x.MatchNewProductsAsync(
                It.IsAny<DateOnly>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Failed_result_schedules_retry_after_two_hours()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(
                day,
                ImportStatus.Failed,
                "Import failed"));

        await using var db = CreateDbContext();

        var service = CreateService(db, importer);

        var before = DateTimeOffset.UtcNow;

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var after = DateTimeOffset.UtcNow;

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);

        Assert.Equal(ImportStatus.Pending, run.Status);
        Assert.Equal((short)1, run.Attempts);
        Assert.NotNull(run.NextAttemptAt);

        Assert.InRange(
            run.NextAttemptAt!.Value,
            before.AddHours(2),
            after.AddHours(2));
    }

    [Fact]
    public async Task Exception_schedules_retry_after_two_hours()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Network error"));

        await using var db = CreateDbContext();

        var service = CreateService(db, importer);

        var before = DateTimeOffset.UtcNow;

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var after = DateTimeOffset.UtcNow;

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);

        Assert.Equal(ImportStatus.Pending, run.Status);
        Assert.Equal((short)1, run.Attempts);
        Assert.NotNull(run.NextAttemptAt);

        Assert.InRange(
            run.NextAttemptAt!.Value,
            before.AddHours(2),
            after.AddHours(2));
    }

    [Fact]
    public async Task Third_failed_attempt_schedules_fourth_attempt()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(
                day,
                ImportStatus.Failed,
                "Still failing"));

        await using var db = CreateDbContext();

        db.ImportRuns.Add(new ImportRunEntity
        {
            Day = day,
            Status = ImportStatus.Pending,
            Attempts = 2,
            Rejected = "{}"
        });

        await db.SaveChangesAsync();

        var service = CreateService(db, importer);

        var before = DateTimeOffset.UtcNow;

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var after = DateTimeOffset.UtcNow;

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);

        Assert.Equal(ImportStatus.Pending, run.Status);
        Assert.Equal((short)3, run.Attempts);
        Assert.NotNull(run.NextAttemptAt);

        Assert.InRange(
            run.NextAttemptAt!.Value,
            before.AddHours(2),
            after.AddHours(2));
    }

    [Fact]
    public async Task Fourth_failed_attempt_sets_final_failed_status()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(
                day,
                ImportStatus.Failed,
                "Still failing"));

        await using var db = CreateDbContext();

        db.ImportRuns.Add(new ImportRunEntity
        {
            Day = day,
            Status = ImportStatus.Pending,
            Attempts = 3,
            Rejected = "{}"
        });

        await db.SaveChangesAsync();

        var service = CreateService(db, importer);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);

        Assert.Equal(ImportStatus.Failed, run.Status);
        Assert.Equal((short)4, run.Attempts);
        Assert.Null(run.NextAttemptAt);

        importer.Verify(
            x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(ImportStatus.Success)]
    [InlineData(ImportStatus.Incomplete)]
    [InlineData(ImportStatus.Failed)]
    public async Task Existing_terminal_run_is_not_reprocessed(
        ImportStatus status)
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();

        await using var db = CreateDbContext();

        db.ImportRuns.Add(new ImportRunEntity
        {
            Day = day,
            Status = status,
            Attempts = 1,
            Rejected = "{}"
        });

        await db.SaveChangesAsync();

        var service = CreateService(db, importer);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        importer.Verify(
            x => x.ImportDayAsync(
                It.IsAny<DateOnly>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Maximum_attempts_marks_run_as_failed_without_importing()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();

        await using var db = CreateDbContext();

        db.ImportRuns.Add(new ImportRunEntity
        {
            Day = day,
            Status = ImportStatus.Pending,
            Attempts = 4,
            Rejected = "{}"
        });

        await db.SaveChangesAsync();

        var service = CreateService(db, importer);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);

        Assert.Equal(ImportStatus.Failed, run.Status);
        Assert.Equal((short)4, run.Attempts);
        Assert.Null(run.NextAttemptAt);

        importer.Verify(
            x => x.ImportDayAsync(
                It.IsAny<DateOnly>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Future_retry_time_does_not_trigger_import()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();

        await using var db = CreateDbContext();

        var nextAttempt = DateTimeOffset.UtcNow.AddMinutes(10);

        db.ImportRuns.Add(new ImportRunEntity
        {
            Day = day,
            Status = ImportStatus.Pending,
            Attempts = 1,
            NextAttemptAt = nextAttempt,
            Rejected = "{}"
        });

        await db.SaveChangesAsync();

        var service = CreateService(db, importer);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);

        Assert.Equal(ImportStatus.Pending, run.Status);
        Assert.Equal((short)1, run.Attempts);
        Assert.Equal(nextAttempt, run.NextAttemptAt);

        importer.Verify(
            x => x.ImportDayAsync(
                It.IsAny<DateOnly>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Successful_import_assesses_promotions_before_snapshot_refresh()
    {
        var day = new DateOnly(2026, 12, 15);
        var steps = new List<string>();

        var importer = new Mock<IPriceImporter>();
        var snapshotSource = new Mock<IPriceSnapshotSource>();
        var promoAnalyzer = new Mock<IPromoAnalyzer>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(day, ImportStatus.Success));

        promoAnalyzer
            .Setup(x => x.AssessDayAsync(day, It.IsAny<CancellationToken>()))
            .Callback(() => steps.Add("assess"))
            .ReturnsAsync(3);

        await using var db = CreateDbContext();

        var service = CreateService(db, importer, snapshotSource: snapshotSource, promoAnalyzer: promoAnalyzer);

        // CreateService sets up LoadAsync; this setup records when it runs.
        snapshotSource
            .Setup(x => x.LoadAsync(It.IsAny<CancellationToken>()))
            .Callback(() => steps.Add("snapshot"))
            .ReturnsAsync(PriceSnapshot.Empty);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        Assert.Equal(["assess", "snapshot"], steps);
    }

    [Fact]
    public async Task Failed_import_does_not_assess_promotions()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();
        var promoAnalyzer = new Mock<IPromoAnalyzer>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(day, ImportStatus.Failed, "Import failed"));

        await using var db = CreateDbContext();

        var service = CreateService(db, importer, promoAnalyzer: promoAnalyzer);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        promoAnalyzer.Verify(
            x => x.AssessDayAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Assessment_failure_keeps_the_import_and_runs_the_next_steps()
    {
        var day = new DateOnly(2026, 12, 15);

        var importer = new Mock<IPriceImporter>();
        var matcher = new Mock<IProductMatcher>();
        var snapshotSource = new Mock<IPriceSnapshotSource>();
        var promoAnalyzer = new Mock<IPromoAnalyzer>();

        importer
            .Setup(x => x.ImportDayAsync(day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResult(day, ImportStatus.Success));

        promoAnalyzer
            .Setup(x => x.AssessDayAsync(day, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        await using var db = CreateDbContext();

        var service = CreateService(db, importer, matcher, snapshotSource, promoAnalyzer);

        await service.ExecuteAttemptAsync(day, CancellationToken.None);

        var run = await db.ImportRuns.SingleAsync(x => x.Day == day);
        Assert.Equal(ImportStatus.Success, run.Status);
        Assert.Null(run.NextAttemptAt);

        snapshotSource.Verify(x => x.LoadAsync(It.IsAny<CancellationToken>()), Times.Once);
        matcher.Verify(x => x.MatchNewProductsAsync(day, It.IsAny<CancellationToken>()), Times.Once);
    }
}
