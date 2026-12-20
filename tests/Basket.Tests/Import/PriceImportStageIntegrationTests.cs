using Basket.Infrastructure.Data.Entities;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Import;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Basket.Domain.Interfaces;
using Moq;
using Basket.Domain.Models;

namespace Basket.Tests.Import;

public sealed class PriceImportStageIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres =
        new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase("basket_import_tests")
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

    private async Task<NpgsqlConnection> OpenConnectionAsync()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<int> ExecuteScalarIntAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<(int ChainId, int StoreId, int ProductId)>
        SeedBaseDataAsync(
            NpgsqlConnection connection,
            NpgsqlTransaction transaction)
    {
        const string sql = """
            INSERT INTO "Chains" ("Name", "IsTest")
            VALUES ('Test Chain_123456789', FALSE)
            RETURNING "Id";
            """;

        await using var chainCommand =
            new NpgsqlCommand(sql, connection, transaction);

        var chainId = Convert.ToInt32(
            await chainCommand.ExecuteScalarAsync());

        await using var storeCommand = new NpgsqlCommand(
            """
            INSERT INTO "Stores"
            ("ChainId", "KzpObjectName", "Address", "Ekatte", "GeoStatus")
            VALUES (@chain, 'Test Store', '', '12345', 0)
            RETURNING "Id";
            """,
            connection,
            transaction);

        storeCommand.Parameters.AddWithValue("chain", chainId);

        var storeId = Convert.ToInt32(
            await storeCommand.ExecuteScalarAsync());

        await using var productCommand = new NpgsqlCommand(
            """
            INSERT INTO "ChainProducts"
            ("ChainId", "Code", "Name", "Category")
            VALUES (@chain, '100', 'Test Product', 1)
            RETURNING "Id";
            """,
            connection,
            transaction);

        productCommand.Parameters.AddWithValue("chain", chainId);

        var productId = Convert.ToInt32(
            await productCommand.ExecuteScalarAsync());

        return (chainId, storeId, productId);
    }

    private static async Task CreateStageWithRowAsync(
        PriceImportStage stage,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string chainName = "Test Chain_123456789",
        string productCode = "100",
        decimal retail = 10m)
    {
        await stage.CreateAsync(connection, transaction, CancellationToken.None);

        await using var command = new NpgsqlCommand(
            """
            INSERT INTO "PriceImportStage"
            (
                "ChainName", "Ekatte", "StoreName",
                "ProductName", "ProductCode", "Category",
                "Retail", "Promo"
            )
            VALUES
            (
                @chain, '12345', 'Test Store',
                'Test Product', @code, 1, @retail, NULL
            );
            """,
            connection,
            transaction);

        command.Parameters.AddWithValue("chain", chainName);
        command.Parameters.AddWithValue("code", productCode);
        command.Parameters.AddWithValue("retail", retail);

        await command.ExecuteNonQueryAsync();
    }



    [Fact]
    public async Task Missing_previous_chain_does_not_modify_existing_prices()
    {
        await using var connection = await OpenConnectionAsync();

        var seedTransaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, seedTransaction);

        await using (var seedPrice = new NpgsqlCommand(
            """
        INSERT INTO "PriceIntervals"
        ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
        VALUES (@store, @product, DATE '2026-12-13', NULL, 10, NULL);
        """,
            connection,
            seedTransaction))
        {
            seedPrice.Parameters.AddWithValue("store", ids.StoreId);
            seedPrice.Parameters.AddWithValue("product", ids.ProductId);
            await seedPrice.ExecuteNonQueryAsync();
        }

        await using (var previousRun = new NpgsqlCommand(
            """
        INSERT INTO "ImportRuns"
        ("Day", "Status", "Attempts", "Chains", "Stores",
         "Rows", "Rejected", "StoresNoGeo", "Error")
        VALUES (DATE '2026-12-13', 1, 0, 1, 1, 1, '{}'::jsonb, 1, NULL);
        """,
            connection,
            seedTransaction))
        {
            await previousRun.ExecuteNonQueryAsync();
        }

        await using (var secondPreviousChain = new NpgsqlCommand(
            """
        INSERT INTO "Chains" ("Name", "IsTest")
        VALUES ('Second Chain_987654321', FALSE)
        RETURNING "Id";
        """,
            connection,
            seedTransaction))
        {
            var secondChainId = Convert.ToInt32(
                await secondPreviousChain.ExecuteScalarAsync());

            await using var chainImport = new NpgsqlCommand(
                """
            INSERT INTO "ChainImportDays" ("ChainId", "Day", "Rows")
            VALUES (@chain, DATE '2026-12-13', 1);
            """,
                connection,
                seedTransaction);

            chainImport.Parameters.AddWithValue("chain", secondChainId);
            await chainImport.ExecuteNonQueryAsync();
        }

        await seedTransaction.CommitAsync();

        // Pokrećemo transakciju za nepotpuni import.
        await using var importTransaction = await connection.BeginTransactionAsync();

        var stage = new PriceImportStage();

        await CreateStageWithRowAsync(
            stage,
            connection,
            importTransaction,
            retail: 10m);

        var day = new DateOnly(2026, 12, 14);

        var completeness = await stage.CheckCompletenessAsync(
            day,
            connection,
            importTransaction,
            CancellationToken.None);

        Assert.False(completeness.IsComplete);

        // Nepotpuni import se izvršava i potvrđuje.
        await stage.MergePricesAsync(
            day,
            ImportStatus.Incomplete,
            connection,
            importTransaction,
            CancellationToken.None);

        await importTransaction.CommitAsync();

        // Proveravamo da je prethodna aktivna cena ostala sačuvana.
        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
        SELECT "Retail", "ToDay"
        FROM "PriceIntervals"
        WHERE "StoreId" = @store
          AND "ChainProductId" = @product
          AND "ToDay" IS NULL;
        """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", ids.StoreId);
        verifyCommand.Parameters.AddWithValue("product", ids.ProductId);

        await using var reader = await verifyCommand.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(10m, reader.GetDecimal(0));
        Assert.True(reader.IsDBNull(1));
        Assert.False(await reader.ReadAsync());
    }


    [Fact]
    public async Task Price_change_closes_old_interval_and_opens_new_interval()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        await using (var seedPrice = new NpgsqlCommand(
            """
            INSERT INTO "PriceIntervals"
            ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
            VALUES (@store, @product, DATE '2026-12-13', NULL, 10, NULL);
            """,
            connection,
            transaction))
        {
            seedPrice.Parameters.AddWithValue("store", ids.StoreId);
            seedPrice.Parameters.AddWithValue("product", ids.ProductId);
            await seedPrice.ExecuteNonQueryAsync();
        }

        var stage = new PriceImportStage();

        await CreateStageWithRowAsync(
            stage, connection, transaction,
            retail: 12m);

        await stage.MergePricesAsync(
     new DateOnly(2026, 12, 14),
     ImportStatus.Success,
     connection,
     transaction,
     CancellationToken.None);

        await transaction.CommitAsync();

        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
            SELECT "FromDay", "ToDay", "Retail"
            FROM "PriceIntervals"
            WHERE "StoreId" = @store
              AND "ChainProductId" = @product
            ORDER BY "FromDay";
            """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", ids.StoreId);
        verifyCommand.Parameters.AddWithValue("product", ids.ProductId);

        await using var reader = await verifyCommand.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(new DateOnly(2026, 12, 13), reader.GetFieldValue<DateOnly>(0));
        Assert.Equal(new DateOnly(2026, 12, 13), reader.GetFieldValue<DateOnly>(1));
        Assert.Equal(10m, reader.GetDecimal(2));

        Assert.True(await reader.ReadAsync());
        Assert.Equal(new DateOnly(2026, 12, 14), reader.GetFieldValue<DateOnly>(0));
        Assert.True(reader.IsDBNull(1));
        Assert.Equal(12m, reader.GetDecimal(2));

        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task Missing_product_in_complete_archive_closes_old_interval()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        int missingProductId;

        await using (var productCommand = new NpgsqlCommand(
            """
            INSERT INTO "ChainProducts"
            ("ChainId", "Code", "Name", "Category")
            VALUES (@chain, '200', 'Missing Product', 1)
            RETURNING "Id";
            """,
            connection,
            transaction))
        {
            productCommand.Parameters.AddWithValue("chain", ids.ChainId);

            missingProductId = Convert.ToInt32(
                await productCommand.ExecuteScalarAsync());
        }

        await using (var seedPrices = new NpgsqlCommand(
            """
            INSERT INTO "PriceIntervals"
            ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
            VALUES
            (@store, @product, DATE '2026-12-13', NULL, 10, NULL),
            (@store, @missing, DATE '2026-12-13', NULL, 15, NULL);
            """,
            connection,
            transaction))
        {
            seedPrices.Parameters.AddWithValue("store", ids.StoreId);
            seedPrices.Parameters.AddWithValue("product", ids.ProductId);
            seedPrices.Parameters.AddWithValue("missing", missingProductId);
            await seedPrices.ExecuteNonQueryAsync();
        }

        var stage = new PriceImportStage();

        await CreateStageWithRowAsync(
            stage, connection, transaction);
        await stage.MergePricesAsync(
            new DateOnly(2026, 12, 14),
            ImportStatus.Success,
            connection,
            transaction,
            CancellationToken.None);

        await transaction.CommitAsync();

        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
            SELECT "ToDay"
            FROM "PriceIntervals"
            WHERE "StoreId" = @store
              AND "ChainProductId" = @missing;
            """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", ids.StoreId);
        verifyCommand.Parameters.AddWithValue("missing", missingProductId);

        var toDay = await verifyCommand.ExecuteScalarAsync();

        Assert.Equal(
            new DateOnly(2026, 12, 13),
            (DateOnly)toDay!);
    }

    [Fact]
    public async Task Reimport_same_day_does_not_create_duplicate_intervals()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        await using (var seedPrices = new NpgsqlCommand(
            """
            INSERT INTO "PriceIntervals"
            ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
            VALUES
            (@store, @product, DATE '2026-12-13', DATE '2026-12-13', 10, NULL),
            (@store, @product, DATE '2026-12-14', NULL, 12, NULL);
            """,
            connection,
            transaction))
        {
            seedPrices.Parameters.AddWithValue("store", ids.StoreId);
            seedPrices.Parameters.AddWithValue("product", ids.ProductId);
            await seedPrices.ExecuteNonQueryAsync();
        }

        var stage = new PriceImportStage();
        var day = new DateOnly(2026, 12, 14);

        await stage.PrepareReimportDayAsync(
            day, connection, transaction, CancellationToken.None);

        await CreateStageWithRowAsync(
            stage, connection, transaction, retail: 12m);

        await stage.MergePricesAsync(
    new DateOnly(2026, 12, 14),
    ImportStatus.Success,
    connection,
    transaction,
    CancellationToken.None);

        await transaction.CommitAsync();

        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
            SELECT COUNT(*)::integer
            FROM "PriceIntervals"
            WHERE "StoreId" = @store
              AND "ChainProductId" = @product
              AND "FromDay" = DATE '2026-12-14';
            """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", ids.StoreId);
        verifyCommand.Parameters.AddWithValue("product", ids.ProductId);

        var count = Convert.ToInt32(await verifyCommand.ExecuteScalarAsync());
        Assert.Equal(1, count);
    }



    [Fact]
    public async Task Import_allows_new_store_with_same_store_count()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        await using (var previousImport = new NpgsqlCommand(
            """
        INSERT INTO "ChainImportDays" ("ChainId", "Day", "Rows")
        VALUES (@chain, DATE '2026-12-13', 1);

        INSERT INTO "StoreImportDays" ("StoreId", "Day")
        VALUES (@store, DATE '2026-12-13');

        INSERT INTO "ImportRuns"
        ("Day", "Status", "Attempts", "Chains", "Stores",
         "Rows", "Rejected", "StoresNoGeo", "Error")
        VALUES
        (DATE '2026-12-13', 1, 0, 1, 1, 1, '{}'::jsonb, 1, NULL);
        """,
            connection,
            transaction))
        {
            previousImport.Parameters.AddWithValue("chain", ids.ChainId);
            previousImport.Parameters.AddWithValue("store", ids.StoreId);
            await previousImport.ExecuteNonQueryAsync();
        }

        var stage = new PriceImportStage();
        await stage.CreateAsync(
            connection, transaction, CancellationToken.None);
        await using (var newStore = new NpgsqlCommand(
            """
        INSERT INTO "PriceImportStage"
        (
            "ChainName", "Ekatte", "StoreName",
            "ProductName", "ProductCode", "Category",
            "Retail", "Promo"
        )
        VALUES
        (
            'Test Chain_123456789', '12345', 'New Store',
            'Test Product', '100', 1, 10, NULL
        );
        """,
            connection,
            transaction))
        {
            await newStore.ExecuteNonQueryAsync();
        }

        var completeness = await stage.CheckCompletenessAsync(
            new DateOnly(2026, 12, 14),
            connection,
            transaction,
            CancellationToken.None);

        Assert.False(completeness.IsComplete);
        Assert.Equal(1, completeness.Chains);
        Assert.Equal(1, completeness.Stores);
        Assert.Equal(1, completeness.StoresNoGeo);

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task Incomplete_import_detects_new_chain()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        // Jučerašnji import sadržao je jedan lanac i jednu prodavnicu.
        await using (var previousImport = new NpgsqlCommand(
            """
        INSERT INTO "ChainImportDays" ("ChainId", "Day", "Rows")
        VALUES (@chain, DATE '2026-12-13', 1);

        INSERT INTO "StoreImportDays" ("StoreId", "Day")
        VALUES (@store, DATE '2026-12-13');

        INSERT INTO "ImportRuns"
        ("Day", "Status", "Attempts", "Chains", "Stores",
         "Rows", "Rejected", "StoresNoGeo", "Error")
        VALUES
        (DATE '2026-12-13', 1, 0, 1, 1, 1, '{}'::jsonb, 1, NULL);
        """,
            connection,
            transaction))
        {
            previousImport.Parameters.AddWithValue("chain", ids.ChainId);
            previousImport.Parameters.AddWithValue("store", ids.StoreId);
            await previousImport.ExecuteNonQueryAsync();
        }

        var stage = new PriceImportStage();
        await stage.CreateAsync(
            connection, transaction, CancellationToken.None);

        // Današnji arhiv sadrži potpuno novi lanac.
        await using (var newChain = new NpgsqlCommand(
            """
        INSERT INTO "PriceImportStage"
        (
            "ChainName", "Ekatte", "StoreName",
            "ProductName", "ProductCode", "Category",
            "Retail", "Promo"
        )
        VALUES
        (
            'New Chain_987654321', '12345', 'New Store',
            'New Product', '200', 1, 5, NULL
        );
        """,
            connection,
            transaction))
        {
            await newChain.ExecuteNonQueryAsync();
        }

        var completeness = await stage.CheckCompletenessAsync(
            new DateOnly(2026, 12, 14),
            connection,
            transaction,
            CancellationToken.None);

        Assert.False(completeness.IsComplete);
        Assert.Equal(1, completeness.Chains);
        Assert.Equal(1, completeness.Stores);
        Assert.Equal(1, completeness.StoresNoGeo);

        await transaction.RollbackAsync();
    }

    [Theory]
    [InlineData("404")]
    [InlineData("timeout")]
    [InlineData("corrupt-zip")]
    public async Task Kzp_failure_or_corrupt_archive_does_not_modify_existing_prices(
        string scenario)
    {
        var day = new DateOnly(2026, 12, 14);

        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        await using (var seedPrice = new NpgsqlCommand(
            """
            INSERT INTO "PriceIntervals"
            ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
            VALUES (@store, @product, DATE '2026-12-13', NULL, 10, NULL);
            """,
            connection,
            transaction))
        {
            seedPrice.Parameters.AddWithValue("store", ids.StoreId);
            seedPrice.Parameters.AddWithValue("product", ids.ProductId);
            await seedPrice.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();

        var kzpClient = new Mock<IKzpOpenDataClient>();

        switch (scenario)
        {
            case "404":
                kzpClient
                    .Setup(x => x.DownloadArchiveAsync(
                        day,
                        It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new HttpRequestException("404 Not Found"));
                break;

            case "timeout":
                kzpClient
                    .Setup(x => x.DownloadArchiveAsync(
                        day,
                        It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new TaskCanceledException("Request timed out"));
                break;

            case "corrupt-zip":
                kzpClient
                    .Setup(x => x.DownloadArchiveAsync(
                        day,
                        It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new byte[] { 1, 2, 3, 4 });
                break;
        }

        await using var db = CreateDbContext();

        var importer = new PriceImporter(
            db,
            kzpClient.Object,
            new KzpZipReader(
                new KzpCsvParser(),
                new KzpRowValidator()),
            new PriceImportStage());

        switch (scenario)
        {
            case "404":
                await Assert.ThrowsAsync<HttpRequestException>(
                    () => importer.ImportDayAsync(
                        day,
                        CancellationToken.None));
                break;

            case "timeout":
                await Assert.ThrowsAsync<TaskCanceledException>(
                    () => importer.ImportDayAsync(
                        day,
                        CancellationToken.None));
                break;

            case "corrupt-zip":
                await Assert.ThrowsAsync<InvalidDataException>(
                    () => importer.ImportDayAsync(
                        day,
                        CancellationToken.None));
                break;
        }

        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
            SELECT "Retail"
            FROM "PriceIntervals"
            WHERE "StoreId" = @store
              AND "ChainProductId" = @product
              AND "ToDay" IS NULL;
            """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", ids.StoreId);
        verifyCommand.Parameters.AddWithValue("product", ids.ProductId);

        var price = Convert.ToDecimal(
            await verifyCommand.ExecuteScalarAsync());

        Assert.Equal(10m, price);

        kzpClient.Verify(
            x => x.DownloadArchiveAsync(
                day,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }


    [Fact]

    public async Task Missing_chain_keeps_its_existing_active_prices()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        int secondChainId;
        int secondStoreId;
        int secondProductId;

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "Chains" ("Name", "IsTest")
        VALUES ('Second Chain_987654321', FALSE)
        RETURNING "Id";
        """,
            connection,
            transaction))
        {
            secondChainId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "Stores"
        ("ChainId", "KzpObjectName", "Address", "Ekatte", "GeoStatus")
        VALUES (@chain, 'Second Store', '', '54321', 0)
        RETURNING "Id";
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("chain", secondChainId);
            secondStoreId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "ChainProducts"
        ("ChainId", "Code", "Name", "Category")
        VALUES (@chain, '200', 'Second Product', 1)
        RETURNING "Id";
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("chain", secondChainId);
            secondProductId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        // Evidentiramo da su oba lanca i obe prodavnice
        // bili prisutni prethodnog dana.
        await using (var presence = new NpgsqlCommand(
            """
        INSERT INTO "ChainImportDays" ("ChainId", "Day", "Rows")
        VALUES
            (@chainA, DATE '2026-12-13', 1),
            (@chainB, DATE '2026-12-13', 1);

        INSERT INTO "StoreImportDays" ("StoreId", "Day")
        VALUES
            (@storeA, DATE '2026-12-13'),
            (@storeB, DATE '2026-12-13');
        """,
            connection,
            transaction))
        {
            presence.Parameters.AddWithValue("chainA", ids.ChainId);
            presence.Parameters.AddWithValue("chainB", secondChainId);
            presence.Parameters.AddWithValue("storeA", ids.StoreId);
            presence.Parameters.AddWithValue("storeB", secondStoreId);

            await presence.ExecuteNonQueryAsync();
        }

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "PriceIntervals"
        ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
        VALUES
            (@storeA, @productA, DATE '2026-12-13', NULL, 10, NULL),
            (@storeB, @productB, DATE '2026-12-13', NULL, 20, NULL);
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("storeA", ids.StoreId);
            command.Parameters.AddWithValue("productA", ids.ProductId);
            command.Parameters.AddWithValue("storeB", secondStoreId);
            command.Parameters.AddWithValue("productB", secondProductId);

            await command.ExecuteNonQueryAsync();
        }

        var stage = new PriceImportStage();

        await CreateStageWithRowAsync(
            stage,
            connection,
            transaction,
            retail: 12m);

        await stage.MergePricesAsync(
            new DateOnly(2026, 12, 14),
            ImportStatus.Success,
            connection,
            transaction,
            CancellationToken.None);

        await transaction.CommitAsync();

        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
        SELECT "Retail", "ToDay"
        FROM "PriceIntervals"
        WHERE "StoreId" = @store
          AND "ChainProductId" = @product
        ORDER BY "FromDay" DESC
        LIMIT 1;
        """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", secondStoreId);
        verifyCommand.Parameters.AddWithValue("product", secondProductId);

        await using var reader = await verifyCommand.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(20m, reader.GetDecimal(0));
        Assert.True(reader.IsDBNull(1));
    }


    [Fact]
    public async Task Missing_store_closes_prices_after_seven_days()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        int secondChainId;
        int secondStoreId;
        int secondProductId;

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "Chains" ("Name", "IsTest")
        VALUES ('Second Chain_987654321', FALSE)
        RETURNING "Id";
        """,
            connection,
            transaction))
        {
            secondChainId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "Stores"
        ("ChainId", "KzpObjectName", "Address", "Ekatte", "GeoStatus")
        VALUES (@chain, 'Second Store', '', '54321', 0)
        RETURNING "Id";
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("chain", secondChainId);
            secondStoreId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "ChainProducts"
        ("ChainId", "Code", "Name", "Category")
        VALUES (@chain, '200', 'Second Product', 1)
        RETURNING "Id";
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("chain", secondChainId);
            secondProductId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        // Evidentiramo prisustvo oba lanca.
        // Prva prodavnica je bila prisutna 13.12,
        // druga prodavnica poslednji put 06.12.
        await using (var presence = new NpgsqlCommand(
            """
        INSERT INTO "ChainImportDays" ("ChainId", "Day", "Rows")
        VALUES
            (@chainA, DATE '2026-12-13', 1),
            (@chainB, DATE '2026-12-13', 1);

        INSERT INTO "StoreImportDays" ("StoreId", "Day")
        VALUES
            (@storeA, DATE '2026-12-13'),
            (@storeB, DATE '2026-12-06');
        """,
            connection,
            transaction))
        {
            presence.Parameters.AddWithValue("chainA", ids.ChainId);
            presence.Parameters.AddWithValue("chainB", secondChainId);
            presence.Parameters.AddWithValue("storeA", ids.StoreId);
            presence.Parameters.AddWithValue("storeB", secondStoreId);

            await presence.ExecuteNonQueryAsync();
        }

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "PriceIntervals"
        ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
        VALUES
            (@storeA, @productA, DATE '2026-12-13', NULL, 10, NULL),
            (@storeB, @productB, DATE '2026-12-13', NULL, 20, NULL);
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("storeA", ids.StoreId);
            command.Parameters.AddWithValue("productA", ids.ProductId);
            command.Parameters.AddWithValue("storeB", secondStoreId);
            command.Parameters.AddWithValue("productB", secondProductId);

            await command.ExecuteNonQueryAsync();
        }

        var stage = new PriceImportStage();

        await CreateStageWithRowAsync(
            stage,
            connection,
            transaction,
            retail: 12m);

        await stage.MergePricesAsync(
    new DateOnly(2026, 12, 14),
    ImportStatus.Success,
    connection,
    transaction,
    CancellationToken.None);

        await transaction.CommitAsync();

        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
        SELECT "Retail", "ToDay"
        FROM "PriceIntervals"
        WHERE "StoreId" = @store
          AND "ChainProductId" = @product
        ORDER BY "FromDay" DESC
        LIMIT 1;
        """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", secondStoreId);
        verifyCommand.Parameters.AddWithValue("product", secondProductId);

        await using var reader = await verifyCommand.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(20m, reader.GetDecimal(0));
        Assert.False(reader.IsDBNull(1));
        Assert.Equal(
            new DateOnly(2026, 12, 13),
            reader.GetFieldValue<DateOnly>(1));
    }

    [Fact]
    public async Task Missing_store_keeps_prices_within_seven_days()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, transaction);

        int secondStoreId;
        int secondProductId;

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "Stores"
        ("ChainId", "KzpObjectName", "Address", "Ekatte", "GeoStatus")
        VALUES (@chain, 'Second Store', '', '54321', 0)
        RETURNING "Id";
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("chain", ids.ChainId);
            secondStoreId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "ChainProducts"
        ("ChainId", "Code", "Name", "Category")
        VALUES (@chain, '200', 'Second Product', 1)
        RETURNING "Id";
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("chain", ids.ChainId);
            secondProductId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        // Lanac je prisutan prethodnog dana,
        // ali druga prodavnica poslednji put je bila prisutna 12.12.
        await using (var presence = new NpgsqlCommand(
            """
        INSERT INTO "ChainImportDays" ("ChainId", "Day", "Rows")
        VALUES (@chain, DATE '2026-12-13', 1);

        INSERT INTO "StoreImportDays" ("StoreId", "Day")
        VALUES
            (@storeA, DATE '2026-12-13'),
            (@storeB, DATE '2026-12-12');
        """,
            connection,
            transaction))
        {
            presence.Parameters.AddWithValue("chain", ids.ChainId);
            presence.Parameters.AddWithValue("storeA", ids.StoreId);
            presence.Parameters.AddWithValue("storeB", secondStoreId);
            await presence.ExecuteNonQueryAsync();
        }

        await using (var command = new NpgsqlCommand(
            """
        INSERT INTO "PriceIntervals"
        ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
        VALUES
            (@storeA, @productA, DATE '2026-12-13', NULL, 10, NULL),
            (@storeB, @productB, DATE '2026-12-12', NULL, 20, NULL);
        """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("storeA", ids.StoreId);
            command.Parameters.AddWithValue("productA", ids.ProductId);
            command.Parameters.AddWithValue("storeB", secondStoreId);
            command.Parameters.AddWithValue("productB", secondProductId);
            await command.ExecuteNonQueryAsync();
        }

        var stage = new PriceImportStage();

        // Današnja arhiva sadrži prvu prodavnicu,
        // ali ne sadrži drugu prodavnicu.
        await CreateStageWithRowAsync(
            stage,
            connection,
            transaction,
            retail: 12m);

        await stage.MergePricesAsync(
            new DateOnly(2026, 12, 14),
            ImportStatus.Success,
            connection,
            transaction,
            CancellationToken.None);

        await transaction.CommitAsync();

        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
        SELECT "Retail", "ToDay"
        FROM "PriceIntervals"
        WHERE "StoreId" = @store
          AND "ChainProductId" = @product
        ORDER BY "FromDay" DESC
        LIMIT 1;
        """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", secondStoreId);
        verifyCommand.Parameters.AddWithValue("product", secondProductId);

        await using var reader = await verifyCommand.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(20m, reader.GetDecimal(0));
        Assert.True(reader.IsDBNull(1));
    }


    [Fact]
    public async Task Historical_backfill_preserves_newer_price_interval()
    {
        await using var connection = await OpenConnectionAsync();
        await using var seedTransaction = await connection.BeginTransactionAsync();

        var ids = await SeedBaseDataAsync(connection, seedTransaction);

        await using (var seedPrices = new NpgsqlCommand(
            """
        INSERT INTO "PriceIntervals"
        ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
        VALUES
            (@store, @product, DATE '2026-12-10', NULL, 10, NULL),
            (@store, @product, DATE '2026-12-15', NULL, 15, NULL);
        """,
            connection,
            seedTransaction))
        {
            seedPrices.Parameters.AddWithValue("store", ids.StoreId);
            seedPrices.Parameters.AddWithValue("product", ids.ProductId);
            await seedPrices.ExecuteNonQueryAsync();
        }

        await seedTransaction.CommitAsync();

        await using var importTransaction = await connection.BeginTransactionAsync();

        var stage = new PriceImportStage();

        await CreateStageWithRowAsync(
            stage,
            connection,
            importTransaction,
            retail: 13m);

        await stage.MergePricesAsync(
            new DateOnly(2026, 12, 13),
            ImportStatus.Success,
            connection,
            importTransaction,
            CancellationToken.None);

        await importTransaction.CommitAsync();

        await using var verifyConnection = await OpenConnectionAsync();

        await using var verifyCommand = new NpgsqlCommand(
            """
        SELECT "FromDay", "ToDay", "Retail"
        FROM "PriceIntervals"
        WHERE "StoreId" = @store
          AND "ChainProductId" = @product
        ORDER BY "FromDay";
        """,
            verifyConnection);

        verifyCommand.Parameters.AddWithValue("store", ids.StoreId);
        verifyCommand.Parameters.AddWithValue("product", ids.ProductId);

        await using var reader = await verifyCommand.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(new DateOnly(2026, 12, 10),
            reader.GetFieldValue<DateOnly>(0));
        Assert.Equal(new DateOnly(2026, 12, 12),
            reader.GetFieldValue<DateOnly>(1));
        Assert.Equal(10m, reader.GetDecimal(2));

        Assert.True(await reader.ReadAsync());
        Assert.Equal(new DateOnly(2026, 12, 13),
            reader.GetFieldValue<DateOnly>(0));
        Assert.Equal(new DateOnly(2026, 12, 14),
            reader.GetFieldValue<DateOnly>(1));
        Assert.Equal(13m, reader.GetDecimal(2));

        Assert.True(await reader.ReadAsync());
        Assert.Equal(new DateOnly(2026, 12, 15),
            reader.GetFieldValue<DateOnly>(0));
        Assert.True(reader.IsDBNull(1));
        Assert.Equal(15m, reader.GetDecimal(2));

        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task First_import_without_historical_data_is_marked_as_complete()
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var stage = new PriceImportStage();

        await CreateStageWithRowAsync(
            stage,
            connection,
            transaction);

        var day = new DateOnly(2026, 12, 18);

        var completeness = await stage.CheckCompletenessAsync(
            day,
            connection,
            transaction,
            CancellationToken.None);

        Assert.True(completeness.IsComplete);
        Assert.Equal(1, completeness.Chains);
        Assert.Equal(1, completeness.Stores);
        Assert.Equal(1, completeness.StoresNoGeo);

        await transaction.RollbackAsync();
    }


    public async Task Import_leaves_test_chains_alone()
    {
        // Test chains are not in the KZP archive (architecture 4.1.1, 5.1): a real import must not report them
        // as missing, must not close or delete their intervals and must keep their import days.
        var day = new DateOnly(2026, 12, 14);
        int recentProduct, recentStore, oldProduct, recentChainId;

        await using (var db = CreateDbContext())
        {
            ChainEntity recent = new() { Name = "Тестова верига_999999999", IsTest = true },
                old = new() { Name = "Стара тестова_999999998", IsTest = true };
            db.AddRange(recent, old);
            await db.SaveChangesAsync();
            StoreEntity recentStoreEntity = new() { ChainId = recent.Id, KzpObjectName = "Т", Address = "", Ekatte = "68134" },
                oldStore = new() { ChainId = old.Id, KzpObjectName = "Т", Address = "", Ekatte = "68134" };
            ChainProductEntity recentProductEntity = new() { ChainId = recent.Id, Code = "T1", Name = "Т", Category = 1 },
                oldProductEntity = new() { ChainId = old.Id, Code = "T2", Name = "Т", Category = 1 };
            db.AddRange(recentStoreEntity, oldStore, recentProductEntity, oldProductEntity);
            await db.SaveChangesAsync();

            db.PriceIntervals.AddRange(
                new() { StoreId = recentStoreEntity.Id, ChainProductId = recentProductEntity.Id, FromDay = day.AddDays(-10), ToDay = day.AddDays(-1), Retail = 2.00m },
                new() { StoreId = recentStoreEntity.Id, ChainProductId = recentProductEntity.Id, FromDay = day, Retail = 2.60m, Promo = 2.08m },
                new() { StoreId = oldStore.Id, ChainProductId = oldProductEntity.Id, FromDay = day.AddDays(-30), Retail = 3.00m });
            for (var d = day.AddDays(-10); d <= day; d = d.AddDays(1))
                db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = recent.Id, Day = d, Rows = 1 });
            db.ChainImportDays.Add(new ChainImportDayEntity { ChainId = old.Id, Day = day.AddDays(-30), Rows = 1 });
            await db.SaveChangesAsync();
            (recentProduct, recentStore, oldProduct, recentChainId) =
                (recentProductEntity.Id, recentStoreEntity.Id, oldProductEntity.Id, recent.Id);
        }

        ImportCompleteness completeness;
        ImportResult result;
        await using (var connection = await OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            var ids = await SeedBaseDataAsync(connection, transaction);
            // The real chain was imported the day before, so a complete archive is expected.
            await using (var presence = new NpgsqlCommand(
                """INSERT INTO "ChainImportDays" ("ChainId", "Day", "Rows") VALUES (@chain, DATE '2026-12-13', 1);""",
                connection, transaction))
            {
                presence.Parameters.AddWithValue("chain", ids.ChainId);
                await presence.ExecuteNonQueryAsync();
            }
            var stage = new PriceImportStage();
            await CreateStageWithRowAsync(stage, connection, transaction, retail: 12m);

            completeness = await stage.CheckCompletenessAsync(day, connection, transaction, CancellationToken.None);
            await stage.PrepareReimportDayAsync(day, connection, transaction, CancellationToken.None);
            await stage.MergeEntitiesAsync(connection, transaction, CancellationToken.None);
            await stage.MergePricesAsync(day, ImportStatus.Success, connection, transaction, CancellationToken.None);
            result = await stage.RecordDailyImportAsync(day, 1, new Dictionary<string, int>(), connection, transaction,
                CancellationToken.None);
            await transaction.CommitAsync();
        }

        Assert.True(completeness.IsComplete);
        Assert.Equal(1, result.Chains);

        await using var verify = CreateDbContext();
        var recentIntervals = await verify.PriceIntervals.AsNoTracking()
            .Where(i => i.StoreId == recentStore && i.ChainProductId == recentProduct)
            .OrderBy(i => i.FromDay).Select(i => new { i.FromDay, i.ToDay, i.Promo }).ToListAsync();
        Assert.Equal(2, recentIntervals.Count);
        Assert.Equal(day.AddDays(-1), recentIntervals[0].ToDay);
        Assert.Equal((day, (DateOnly?)null, (decimal?)2.08m), (recentIntervals[1].FromDay, recentIntervals[1].ToDay, recentIntervals[1].Promo));

        Assert.Null((await verify.PriceIntervals.AsNoTracking().SingleAsync(i => i.ChainProductId == oldProduct)).ToDay);
        Assert.True(await verify.ChainImportDays.AnyAsync(d => d.ChainId == recentChainId && d.Day == day));
    }

}
