
using System.Text.Json;
using Basket.Domain.Models;
using Npgsql;
using NpgsqlTypes;

namespace Basket.Infrastructure.Import;

public sealed record ImportCompleteness(
    int Chains,
    int Stores,
    int StoresNoGeo,
    bool IsComplete);

public sealed class PriceImportStage
{

    public async Task CreateIndexesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        const string sql = """
        CREATE INDEX "IX_PriceImportStage_ChainStoreProduct"
        ON "PriceImportStage"
        (
            (RIGHT("ChainName", 9)),
            "Ekatte",
            "StoreName",
            "ProductCode"
        );

        CREATE INDEX "IX_PriceImportStage_ChainProduct"
        ON "PriceImportStage"
        (
            (RIGHT("ChainName", 9)),
            "ProductCode"
        );

        ANALYZE "PriceImportStage";
        """;

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task CreateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        const string sql = """
            CREATE TEMP TABLE "PriceImportStage"
            (
                "ChainName" text NOT NULL,
                "Ekatte" char(5) NOT NULL,
                "StoreName" text NOT NULL,
                "ProductName" text NOT NULL,
                "ProductCode" text NOT NULL,
                "Category" smallint NOT NULL,
                "Retail" numeric(10,2) NOT NULL,
                "Promo" numeric(10,2)
            ) ON COMMIT DROP;
            """;

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(ct);
    }

    public void Write(
        NpgsqlBinaryImporter importer,
        string chainName,
        KzpCsvRow row,
        decimal retail,
        decimal? promo)
    {
        importer.StartRow();
        importer.Write(chainName, NpgsqlDbType.Text);
        importer.Write(row.Ekatte, NpgsqlDbType.Char);
        importer.Write(row.StoreName, NpgsqlDbType.Text);
        importer.Write(row.ProductName, NpgsqlDbType.Text);
        importer.Write(row.ProductCode, NpgsqlDbType.Text);
        importer.Write(short.Parse(row.Category), NpgsqlDbType.Smallint);
        importer.Write(retail, NpgsqlDbType.Numeric);

        if (promo.HasValue)
            importer.Write(promo.Value, NpgsqlDbType.Numeric);
        else
            importer.WriteNull();
    }

    public Task ValidateImportDayAsync(
        DateOnly day,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        // Historical imports are allowed. MergePricesAsync bounds each
        // interval by the next known interval for the same store/product.
        return Task.CompletedTask;
    }



    public async Task<ImportCompleteness> CheckCompletenessAsync(
        DateOnly day,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        const string sql = """
        WITH recent_chains AS
        (
            SELECT DISTINCT RIGHT(c."Name", 9) AS "ChainKey"
            FROM "ChainImportDays" cid
            JOIN "Chains" c ON c."Id" = cid."ChainId"
            WHERE cid."Day" >= @day - 7
              AND cid."Day" < @day
              AND NOT c."IsTest" -- test chains are not part of the archive (4.1.1)
        ),
        stage_chains AS
        (
            SELECT DISTINCT RIGHT("ChainName", 9) AS "ChainKey"
            FROM "PriceImportStage"
        ),
        missing_chains AS
        (
            SELECT "ChainKey" FROM recent_chains
            EXCEPT
            SELECT "ChainKey" FROM stage_chains
        ),
        recent_stores AS
        (
            SELECT DISTINCT
                st."Id",
                st."ChainId",
                BTRIM(st."Ekatte"::text) AS "Ekatte",
                BTRIM(st."KzpObjectName") AS "StoreName"
            FROM "StoreImportDays" sid
            JOIN "Stores" st ON st."Id" = sid."StoreId"
            WHERE sid."Day" >= @day - 7
              AND sid."Day" < @day
        ),
        stage_stores AS
        (
            SELECT DISTINCT
                RIGHT("ChainName", 9) AS "ChainKey",
                BTRIM("Ekatte"::text) AS "Ekatte",
                BTRIM("StoreName") AS "StoreName"
            FROM "PriceImportStage"
        ),
        missing_stores AS
        (
            SELECT rs."Id"
            FROM recent_stores rs
            JOIN "Chains" c ON c."Id" = rs."ChainId"
            WHERE NOT EXISTS
            (
                SELECT 1
                FROM stage_stores ss
                WHERE ss."ChainKey" = RIGHT(c."Name", 9)
                  AND ss."Ekatte" = rs."Ekatte"
                  AND ss."StoreName" = rs."StoreName"
            )
        )
        SELECT
            (SELECT COUNT(*)::integer FROM stage_chains),
            (SELECT COUNT(*)::integer FROM stage_stores),
            (
                SELECT COUNT(*)::integer
                FROM stage_stores ss
                LEFT JOIN "Chains" c
                  ON RIGHT(c."Name", 9) = ss."ChainKey"
                LEFT JOIN "Stores" st
                  ON st."ChainId" = c."Id"
                 AND BTRIM(st."Ekatte"::text) = ss."Ekatte"
                 AND BTRIM(st."KzpObjectName") = ss."StoreName"
                WHERE st."Id" IS NULL OR st."GeoStatus" = 0
            ),
            (SELECT COUNT(*)::integer FROM missing_chains),
            (SELECT COUNT(*)::integer FROM recent_chains),
            (SELECT COUNT(*)::integer FROM missing_stores);
        """;

        await using var command = new NpgsqlCommand(sql, connection, transaction);

        command.Parameters.AddWithValue(
            "day", NpgsqlDbType.Date, day.ToDateTime(TimeOnly.MinValue));

        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);

        var chains = reader.GetInt32(0);
        var stores = reader.GetInt32(1);
        var storesNoGeo = reader.GetInt32(2);
        var missingChains = reader.GetInt32(3);
        var recentChains = reader.GetInt32(4);
        var missingStores = reader.GetInt32(5);
        var isComplete =
     chains > 0 &&
     missingChains == 0 &&
     missingStores == 0 &&
     stores > 0;
        return new ImportCompleteness(
            chains,
            stores,
            storesNoGeo,
            isComplete);
    }




    public async Task RecordIncompleteImportAsync(
        DateOnly day,
        int rows,
        IReadOnlyDictionary<string, int> rejected,
        ImportCompleteness completeness,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        const string sql = """
            INSERT INTO "ImportRuns"
            (
                "Day", "Status", "Attempts", "Chains", "Stores",
                "Rows", "Rejected", "StoresNoGeo", "Error"
            )
            VALUES
            (
                @day, @status, 0, @chains, @stores,
                @rows, @rejected, @storesNoGeo, @error
            )
            ON CONFLICT ("Day") DO UPDATE SET
                "Status" = EXCLUDED."Status",
                "Chains" = EXCLUDED."Chains",
                "Stores" = EXCLUDED."Stores",
                "Rows" = EXCLUDED."Rows",
                "Rejected" = EXCLUDED."Rejected",
                "StoresNoGeo" = EXCLUDED."StoresNoGeo",
                "Error" = EXCLUDED."Error";
            """;

        await using var command = new NpgsqlCommand(sql, connection, transaction);

        command.Parameters.AddWithValue(
            "day", NpgsqlDbType.Date, day.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue(
            "status", NpgsqlDbType.Smallint, (short)ImportStatus.Incomplete);
        command.Parameters.AddWithValue("chains", completeness.Chains);
        command.Parameters.AddWithValue("stores", completeness.Stores);
        command.Parameters.AddWithValue("rows", rows);
        command.Parameters.AddWithValue(
            "rejected", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(rejected));
        command.Parameters.AddWithValue(
            "storesNoGeo", completeness.StoresNoGeo);
        command.Parameters.AddWithValue(
            "error",
            $"Chain/store counts differ from the previous calendar day. " +
            $"Received: {completeness.Chains} chains, {completeness.Stores} stores.");

        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task PrepareReimportDayAsync(
        DateOnly day,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        const string sql = """
            -- Test chains are not in the archive, so their intervals are kept (4.1.1).
            DELETE FROM "PriceIntervals" AS p
            WHERE p."FromDay" = @day
              AND NOT EXISTS
              (
                  SELECT 1 FROM "Stores" s JOIN "Chains" c ON c."Id" = s."ChainId"
                  WHERE s."Id" = p."StoreId" AND c."IsTest"
              );

            UPDATE "PriceIntervals" AS p
            SET "ToDay" = NULL
            WHERE p."ToDay" = @previousDay
              AND NOT EXISTS
              (
                  SELECT 1 FROM "Stores" s JOIN "Chains" c ON c."Id" = s."ChainId"
                  WHERE s."Id" = p."StoreId" AND c."IsTest"
              )
              AND NOT EXISTS
              (
                  SELECT 1
                  FROM "PriceIntervals" newer
                  WHERE newer."StoreId" = p."StoreId"
                    AND newer."ChainProductId" = p."ChainProductId"
                    AND newer."FromDay" > @day
              );
            """;

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(
            "day", NpgsqlDbType.Date, day.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue(
            "previousDay", NpgsqlDbType.Date,
            day.AddDays(-1).ToDateTime(TimeOnly.MinValue));

        await command.ExecuteNonQueryAsync(ct);
    }


    public async Task MergeEntitiesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct)
    {
        async Task ExecuteStepAsync(string name, string sql)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            Console.WriteLine($"[IMPORT] Starting: {name}");

            await using var command = new NpgsqlCommand(sql, connection, transaction)
            {
                CommandTimeout = 180
            };

            var affected = await command.ExecuteNonQueryAsync(ct);
            stopwatch.Stop();

            Console.WriteLine(
                $"[IMPORT] Finished: {name}; affected={affected}; elapsed={stopwatch.Elapsed}");
        }

        const string mergeChainsSql = """
            INSERT INTO "Chains" ("Name", "IsTest")
            SELECT DISTINCT s."ChainName", FALSE
            FROM "PriceImportStage" s
            WHERE NOT EXISTS
            (
                SELECT 1 FROM "Chains" c
                WHERE RIGHT(c."Name", 9) = RIGHT(s."ChainName", 9)
            );
            """;

        await ExecuteStepAsync("Merge chains", mergeChainsSql);

        const string mergeStoresSql = """
            INSERT INTO "Stores"
            ("ChainId", "KzpObjectName", "Address", "Ekatte", "GeoStatus")
            SELECT DISTINCT c."Id", s."StoreName", '', s."Ekatte", 0
            FROM "PriceImportStage" s
            JOIN "Chains" c
              ON RIGHT(c."Name", 9) = RIGHT(s."ChainName", 9)
            WHERE NOT EXISTS
            (
                SELECT 1 FROM "Stores" st
                WHERE st."ChainId" = c."Id"
                  AND st."Ekatte" = s."Ekatte"
                  AND st."KzpObjectName" = s."StoreName"
            );
            """;

        await ExecuteStepAsync("Merge stores", mergeStoresSql);

        const string mergeChainProductsSql = """
            INSERT INTO "ChainProducts"
            ("ChainId", "Code", "Name", "Category")
            SELECT source."ChainId",
                   source."ProductCode",
                   source."ProductName",
                   source."Category"
            FROM
            (
                SELECT DISTINCT ON (c."Id", s."ProductCode")
                       c."Id" AS "ChainId",
                       s."ProductCode",
                       s."ProductName",
                       s."Category"
                FROM "PriceImportStage" s
                JOIN "Chains" c
                  ON RIGHT(c."Name", 9) = RIGHT(s."ChainName", 9)
                ORDER BY c."Id", s."ProductCode",
                         s."ProductName", s."Category"
            ) source
            WHERE NOT EXISTS
            (
                SELECT 1 FROM "ChainProducts" p
                WHERE p."ChainId" = source."ChainId"
                  AND p."Code" = source."ProductCode"
            );
            """;

        await ExecuteStepAsync("Merge chain products", mergeChainProductsSql);

        const string updateChainProductsSql = """
            UPDATE "ChainProducts" p
            SET "Name" = source."ProductName",
                "Category" = source."Category"
            FROM
            (
                SELECT DISTINCT ON (c."Id", s."ProductCode")
                       c."Id" AS "ChainId",
                       s."ProductCode",
                       s."ProductName",
                       s."Category"
                FROM "PriceImportStage" s
                JOIN "Chains" c
                  ON RIGHT(c."Name", 9) = RIGHT(s."ChainName", 9)
                ORDER BY c."Id", s."ProductCode",
                         s."ProductName", s."Category"
            ) source
            WHERE p."ChainId" = source."ChainId"
              AND p."Code" = source."ProductCode";
            """;

        await ExecuteStepAsync("Update chain products", updateChainProductsSql);
    }


    public async Task MergePricesAsync(
    DateOnly day,
    ImportStatus status,
    NpgsqlConnection connection,
    NpgsqlTransaction transaction,
    CancellationToken ct)
    {
        var previousDay = day.AddDays(-1);

        async Task ExecuteStepAsync(string name, string sql)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            Console.WriteLine($"[IMPORT] Starting: {name}");

            if (name == "Insert new price intervals")
            {
                await using (var plannerCommand = new NpgsqlCommand(
                    "SET LOCAL enable_nestloop = off;",
                    connection,
                    transaction))
                {
                    await plannerCommand.ExecuteNonQueryAsync(ct);
                }

                await using var countCommand = new NpgsqlCommand(
                    """SELECT COUNT(*) FROM pg_temp."PriceImportStage" """,
                    connection,
                    transaction);

                var stageCount = await countCommand.ExecuteScalarAsync(ct);
                Console.WriteLine($"[IMPORT] Stage rows: {stageCount}");

                Console.WriteLine("[IMPORT] Query execution plan:");

                await using var explainCommand = new NpgsqlCommand(
                    $"EXPLAIN (VERBOSE, COSTS, SETTINGS) {sql}",
                    connection,
                    transaction)
                {
                    CommandTimeout = 30
                };

                explainCommand.Parameters.AddWithValue(
                    "day",
                    NpgsqlDbType.Date,
                    day.ToDateTime(TimeOnly.MinValue));

                explainCommand.Parameters.AddWithValue(
                    "previousDay",
                    NpgsqlDbType.Date,
                    previousDay.ToDateTime(TimeOnly.MinValue));

                await using var reader = await explainCommand.ExecuteReaderAsync(ct);

                while (await reader.ReadAsync(ct))
                {
                    Console.WriteLine(reader.GetString(0));
                }
            }

            await using var command = new NpgsqlCommand(
                sql, connection, transaction)
            {
                CommandTimeout = 180
            };

            command.Parameters.AddWithValue(
                "day", NpgsqlDbType.Date, day.ToDateTime(TimeOnly.MinValue));

            command.Parameters.AddWithValue(
                "previousDay", NpgsqlDbType.Date,
                previousDay.ToDateTime(TimeOnly.MinValue));

            var affected = await command.ExecuteNonQueryAsync(ct);

            stopwatch.Stop();

            Console.WriteLine(
                $"[IMPORT] Finished: {name}; affected={affected}; " +
                $"elapsed={stopwatch.Elapsed}");
        }

        // Split any existing interval that covers the imported day.
        // This is required for historical backfills as well as current imports.
        const string closeChangedSql = """
    UPDATE "PriceIntervals" price
    SET "ToDay" = @previousDay
    FROM "PriceImportStage" stage
    JOIN "Chains" chain
      ON RIGHT(chain."Name", 9) = RIGHT(stage."ChainName", 9)
    JOIN "Stores" store
      ON store."ChainId" = chain."Id"
     AND store."Ekatte" = stage."Ekatte"
     AND store."KzpObjectName" = stage."StoreName"
    JOIN "ChainProducts" product
      ON product."ChainId" = chain."Id"
     AND product."Code" = stage."ProductCode"
    WHERE price."StoreId" = store."Id"
      AND price."ChainProductId" = product."Id"
      AND price."FromDay" < @day
      AND (price."ToDay" IS NULL OR price."ToDay" >= @day);
    """;

        await ExecuteStepAsync("Close existing intervals for imported prices", closeChangedSql);


        const string closeMissingSql = """
    UPDATE "PriceIntervals" price
    SET "ToDay" = @previousDay
    FROM "Stores" store
    JOIN "Chains" chain
      ON chain."Id" = store."ChainId"
    WHERE price."StoreId" = store."Id"
      AND price."FromDay" < @day
      AND (price."ToDay" IS NULL OR price."ToDay" >= @day)

      -- Lanac mora biti prisutan u aktuelnoj arhivi.
      AND EXISTS
      (
          SELECT 1
          FROM "PriceImportStage" present_chain
          WHERE RIGHT(present_chain."ChainName", 9) =
                RIGHT(chain."Name", 9)
      )

      -- Prodavnica mora biti prisutna u aktuelnoj arhivi.
      -- Ako nedostaje, čuvamo njene stare cene do isteka 7 dana.
      AND EXISTS
      (
          SELECT 1
          FROM "PriceImportStage" present_store
          WHERE RIGHT(present_store."ChainName", 9) =
                RIGHT(chain."Name", 9)
            AND BTRIM(present_store."Ekatte"::text) =
                BTRIM(store."Ekatte"::text)
            AND BTRIM(present_store."StoreName") =
                BTRIM(store."KzpObjectName")
      )

      -- Zatvaramo samo proizvod koji nedostaje
      -- u prodavnici koja jeste prisutna.
      AND NOT EXISTS
      (
          SELECT 1
          FROM "ChainProducts" product
          JOIN "PriceImportStage" stage
            ON RIGHT(stage."ChainName", 9) =
               RIGHT(chain."Name", 9)
           AND BTRIM(stage."Ekatte"::text) =
               BTRIM(store."Ekatte"::text)
           AND BTRIM(stage."StoreName") =
               BTRIM(store."KzpObjectName")
           AND stage."ProductCode" = product."Code"
          WHERE product."ChainId" = chain."Id"
            AND product."Id" = price."ChainProductId"
      );
    """;


        if (status == ImportStatus.Success)
        {
            await ExecuteStepAsync("Close missing prices", closeMissingSql);
        }
        else
        {
            Console.WriteLine(
                "[IMPORT] Skipping close missing prices because archive is incomplete.");
        }
        const string closeExpiredStoresSql = """
    UPDATE "PriceIntervals" price
    SET "ToDay" = @previousDay
    FROM "Stores" store
    JOIN "Chains" chain
      ON chain."Id" = store."ChainId"
    WHERE price."StoreId" = store."Id"
      AND NOT chain."IsTest" -- the 7-day rule does not apply to test chains (4.1.1)
      AND price."FromDay" < @day
      AND (price."ToDay" IS NULL OR price."ToDay" >= @day)
      AND NOT EXISTS
      (
          SELECT 1
          FROM "PriceImportStage" stage
          WHERE RIGHT(stage."ChainName", 9) =
                RIGHT(chain."Name", 9)
            AND BTRIM(stage."Ekatte"::text) =
                BTRIM(store."Ekatte"::text)
            AND BTRIM(stage."StoreName") =
                BTRIM(store."KzpObjectName")
      )
      AND NOT EXISTS
      (
          SELECT 1
          FROM "StoreImportDays" sid
          WHERE sid."StoreId" = store."Id"
            AND sid."Day" >= @day - 7
            AND sid."Day" < @day
      );
    """;

        await ExecuteStepAsync(
            "Close expired missing stores",
            closeExpiredStoresSql);

        const string closeExpiredChainsSql = """
    UPDATE "PriceIntervals" price
    SET "ToDay" = @previousDay
    FROM "Stores" store
    JOIN "Chains" chain
      ON chain."Id" = store."ChainId"
    WHERE price."StoreId" = store."Id"
      AND NOT chain."IsTest" -- the 7-day rule does not apply to test chains (4.1.1)
      AND price."FromDay" < @day
      AND (price."ToDay" IS NULL OR price."ToDay" >= @day)
      AND NOT EXISTS
      (
          SELECT 1
          FROM "PriceImportStage" stage
          WHERE RIGHT(stage."ChainName", 9) =
                RIGHT(chain."Name", 9)
      )
      AND NOT EXISTS
      (
          SELECT 1
          FROM "ChainImportDays" cid
          WHERE cid."ChainId" = chain."Id"
            AND cid."Day" >= @day - 7
            AND cid."Day" < @day
      );
    """;

        await ExecuteStepAsync(
            "Close expired missing chains",
            closeExpiredChainsSql);

        // The imported interval ends immediately before the next known
        // interval. This prevents overlap and preserves newer prices.
        const string insertNewSql = """
    INSERT INTO "PriceIntervals"
    ("StoreId", "ChainProductId", "FromDay", "ToDay", "Retail", "Promo")
    SELECT
        store."Id",
        product."Id",
        @day,
        next_price."FromDay" - 1,
        stage."Retail",
        stage."Promo"
    FROM "PriceImportStage" stage
    JOIN "Chains" chain
      ON RIGHT(chain."Name", 9) = RIGHT(stage."ChainName", 9)
    JOIN "Stores" store
      ON store."ChainId" = chain."Id"
     AND store."Ekatte" = stage."Ekatte"
     AND store."KzpObjectName" = stage."StoreName"
    JOIN "ChainProducts" product
      ON product."ChainId" = chain."Id"
     AND product."Code" = stage."ProductCode"
    LEFT JOIN LATERAL
    (
        SELECT MIN(existing."FromDay") AS "FromDay"
        FROM "PriceIntervals" existing
        WHERE existing."StoreId" = store."Id"
          AND existing."ChainProductId" = product."Id"
          AND existing."FromDay" > @day
    ) next_price ON TRUE
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM "PriceIntervals" existing
        WHERE existing."StoreId" = store."Id"
          AND existing."ChainProductId" = product."Id"
          AND existing."FromDay" = @day
    );
    """;

        await ExecuteStepAsync("Insert new price intervals", insertNewSql);
    }

    public async Task<ImportResult> RecordDailyImportAsync(
    DateOnly day,
    int rows,
    IReadOnlyDictionary<string, int> rejected,
    NpgsqlConnection connection,
    NpgsqlTransaction transaction,
    CancellationToken ct,
    ImportStatus status = ImportStatus.Success,
    string? error = null)
    {
        const string presenceSql = """
        DELETE FROM "ChainImportDays" cid
        USING "Chains" c
        WHERE cid."Day" = @day AND c."Id" = cid."ChainId" AND NOT c."IsTest";
        DELETE FROM "StoreImportDays" WHERE "Day" = @day;

        INSERT INTO "ChainImportDays" ("ChainId", "Day", "Rows")
        SELECT c."Id", @day, COUNT(*)::integer
        FROM "PriceImportStage" s
        JOIN "Chains" c
          ON RIGHT(c."Name", 9) = RIGHT(s."ChainName", 9)
        GROUP BY c."Id";

        INSERT INTO "StoreImportDays" ("StoreId", "Day")
        SELECT DISTINCT st."Id", @day
        FROM "PriceImportStage" s
        JOIN "Chains" c
          ON RIGHT(c."Name", 9) = RIGHT(s."ChainName", 9)
        JOIN "Stores" st
          ON st."ChainId" = c."Id"
         AND st."Ekatte" = s."Ekatte"
         AND st."KzpObjectName" = s."StoreName";
        """;

        await using (var presenceCommand = new NpgsqlCommand(
            presenceSql, connection, transaction))
        {
            presenceCommand.Parameters.AddWithValue(
                "day", NpgsqlDbType.Date, day.ToDateTime(TimeOnly.MinValue));

            await presenceCommand.ExecuteNonQueryAsync(ct);
        }

        const string countSql = """
        SELECT
            (SELECT COUNT(DISTINCT cid."ChainId")::integer
             FROM "ChainImportDays" cid JOIN "Chains" c ON c."Id" = cid."ChainId"
             WHERE cid."Day" = @day AND NOT c."IsTest"),
            (SELECT COUNT(DISTINCT "StoreId")::integer
             FROM "StoreImportDays" WHERE "Day" = @day),
            (SELECT COUNT(DISTINCT st."Id")::integer
             FROM "PriceImportStage" s
             JOIN "Chains" c
               ON RIGHT(c."Name", 9) = RIGHT(s."ChainName", 9)
             JOIN "Stores" st
               ON st."ChainId" = c."Id"
              AND st."Ekatte" = s."Ekatte"
              AND st."KzpObjectName" = s."StoreName"
             WHERE st."GeoStatus" = 0);
        """;

        int chains;
        int stores;
        int storesNoGeo;

        await using (var countCommand = new NpgsqlCommand(
            countSql, connection, transaction))
        {
            countCommand.Parameters.AddWithValue(
                "day", NpgsqlDbType.Date, day.ToDateTime(TimeOnly.MinValue));

            await using var reader = await countCommand.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);

            chains = reader.GetInt32(0);
            stores = reader.GetInt32(1);
            storesNoGeo = reader.GetInt32(2);
        }

        const string upsertRun = """
        INSERT INTO "ImportRuns"
        (
            "Day", "Status", "Attempts", "Chains", "Stores",
            "Rows", "Rejected", "StoresNoGeo", "Error"
        )
        VALUES
        (
            @day, @status, 0, @chains, @stores,
            @rows, @rejected, @storesNoGeo, @error
        )
        ON CONFLICT ("Day") DO UPDATE SET
            "Status" = EXCLUDED."Status",
            "Chains" = EXCLUDED."Chains",
            "Stores" = EXCLUDED."Stores",
            "Rows" = EXCLUDED."Rows",
            "Rejected" = EXCLUDED."Rejected",
            "StoresNoGeo" = EXCLUDED."StoresNoGeo",
            "Error" = EXCLUDED."Error",
            "NextAttemptAt" = NULL;
        """;

        await using (var runCommand = new NpgsqlCommand(
            upsertRun, connection, transaction))
        {
            runCommand.Parameters.AddWithValue(
                "day", NpgsqlDbType.Date, day.ToDateTime(TimeOnly.MinValue));

            runCommand.Parameters.AddWithValue(
                "status", NpgsqlDbType.Smallint, (short)status);

            runCommand.Parameters.AddWithValue("chains", chains);
            runCommand.Parameters.AddWithValue("stores", stores);
            runCommand.Parameters.AddWithValue("rows", rows);

            runCommand.Parameters.AddWithValue(
                "rejected", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(rejected));

            runCommand.Parameters.AddWithValue("storesNoGeo", storesNoGeo);

            runCommand.Parameters.AddWithValue(
                "error", NpgsqlDbType.Text, (object?)error ?? DBNull.Value);

            await runCommand.ExecuteNonQueryAsync(ct);
        }

        return new ImportResult(
            day,
            status,
            0,
            chains,
            stores,
            rows,
            rejected,
            storesNoGeo,
            error);
    }
}
