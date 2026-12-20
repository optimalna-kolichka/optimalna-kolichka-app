using System.IO.Compression;
using System.Text;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Import;
using Microsoft.EntityFrameworkCore;
using Moq;
using Testcontainers.PostgreSql;

namespace Basket.Tests.Import;

/// <summary>Внос на цял архив през PriceImporter (FR-02, FR-04).</summary>
public sealed class PriceImporterArchiveTests : IAsyncLifetime
{
    private const string Header =
        "Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция";

    private readonly PostgreSqlContainer _postgres =
        new PostgreSqlBuilder("postgres:16-alpine").Build();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Duplicate_rows_keep_the_first_and_reject_the_rest()
    {
        var day = new DateOnly(2026, 12, 14);

        var result = await ImportAsync(day, ("CHAIN_123456789.csv", """
            68134,Store 1,Milk 1 l,100,1,1.00,
            68134,Store 1,Milk 1 l,100,1,2.00,
            68134,Store 1,Milk 1 l,100,1,3.00,
            """));

        Assert.Equal(1, result.Rows);
        Assert.Equal(2, result.Rejected["duplicate"]);
        await using var db = CreateDbContext();
        Assert.Equal(1.00m, (await db.PriceIntervals.SingleAsync()).Retail);
    }

    [Fact]
    public async Task Archive_without_valid_rows_is_corrupt()
    {
        // FR-02: ако от архива не се прочете нито един валиден запис, той се смята за повреден (FR-03).
        var day = new DateOnly(2026, 12, 14);

        await Assert.ThrowsAsync<InvalidDataException>(() => ImportAsync(day, ("CHAIN_123456789.csv", """
            68134,Store 1,Milk 1 l,100,1,abc,
            """)));

        await using var db = CreateDbContext();
        Assert.False(await db.ChainImportDays.AnyAsync());
        Assert.False(await db.PriceIntervals.AnyAsync());
    }

    [Fact]
    public async Task Incomplete_day_names_the_missing_chains()
    {
        // FR-04: отчетът показва липсващите вериги.
        await ImportAsync(new DateOnly(2026, 12, 13),
            ("FIRST_123456789.csv", "68134,Store 1,Milk 1 l,100,1,1.00,"),
            ("SECOND_987654321.csv", "68134,Store 2,Bread,200,2,2.00,"));

        var result = await ImportAsync(new DateOnly(2026, 12, 14),
            ("FIRST_123456789.csv", "68134,Store 1,Milk 1 l,100,1,1.00,"));

        Assert.Equal(ImportStatus.Incomplete, result.Status);
        Assert.Contains("SECOND_987654321", result.Error);
    }

    [Fact]
    public async Task Unchanged_price_extends_its_interval_and_a_change_opens_a_new_one()
    {
        // Т. 4.1.1 от архитектурата: цените се пазят като интервали, а не по ред за всеки ден.
        const string file = "CHAIN_123456789.csv";
        await ImportAsync(new DateOnly(2026, 12, 12), (file, "68134,Store 1,Milk 1 l,100,1,1.00,0.80"));
        await ImportAsync(new DateOnly(2026, 12, 13), (file, "68134,Store 1,Milk 1 l,100,1,1.00,0.80"));
        await ImportAsync(new DateOnly(2026, 12, 14), (file, "68134,Store 1,Milk 1 l,100,1,1.20,"));

        await using var db = CreateDbContext();
        var intervals = await db.PriceIntervals.OrderBy(x => x.FromDay)
            .Select(x => new { x.FromDay, x.ToDay, x.Retail, x.Promo }).ToListAsync();

        Assert.Equal(2, intervals.Count);
        Assert.Equal(new { FromDay = new DateOnly(2026, 12, 12), ToDay = (DateOnly?)new DateOnly(2026, 12, 13), Retail = 1.00m, Promo = (decimal?)0.80m }, intervals[0]);
        Assert.Equal(new { FromDay = new DateOnly(2026, 12, 14), ToDay = (DateOnly?)null, Retail = 1.20m, Promo = (decimal?)null }, intervals[1]);
    }

    private async Task<ImportResult> ImportAsync(DateOnly day, params (string File, string Rows)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var (file, rows) in files)
            {
                await using var writer = new StreamWriter(zip.CreateEntry(file).Open(), new UTF8Encoding(false));
                await writer.WriteAsync(Header + "\n" + rows);
            }
        }

        var client = new Mock<IKzpOpenDataClient>();
        client.Setup(x => x.DownloadArchiveAsync(day, It.IsAny<CancellationToken>())).ReturnsAsync(stream.ToArray());

        await using var db = CreateDbContext();
        var importer = new PriceImporter(
            db, client.Object, new KzpZipReader(new KzpCsvParser(), new KzpRowValidator()), new PriceImportStage());
        return await importer.ImportDayAsync(day, CancellationToken.None);
    }

    private AppDbContext CreateDbContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
}
