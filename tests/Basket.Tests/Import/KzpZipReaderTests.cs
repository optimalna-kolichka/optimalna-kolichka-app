
using System.IO.Compression;
using System.Text;
using Basket.Infrastructure.Import;
using Xunit.Abstractions;
namespace Basket.Tests.Import;

public class KzpZipReaderTests
{
    private readonly ITestOutputHelper _output;

    public KzpZipReaderTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData("14")]
    [InlineData("15")]
    [InlineData("16")]
    public void Process_RealDecemberArchive_ReportsImportStatistics(string day)
    {
        var path = $"/tmp/kzp-2026-12-{day}.zip";

        Assert.True(File.Exists(path), $"ZIP not found: {path}");

        var reader = new KzpZipReader(
            new KzpCsvParser(),
            new KzpRowValidator());

        var summaries = reader.Process(
            File.ReadAllBytes(path),
            (_, _, _) => { });

        _output.WriteLine($"CSV files: {summaries.Count}");
        _output.WriteLine($"Valid rows: {summaries.Sum(x => x.Rows)}");

        var rejected = summaries
            .SelectMany(x => x.Rejected)
            .GroupBy(x => x.Key)
            .Select(g => new
            {
                Reason = g.Key,
                Count = g.Sum(x => x.Value)
            })
            .OrderByDescending(x => x.Count);

        _output.WriteLine("REJECTED ROWS:");

        foreach (var item in rejected)
            _output.WriteLine($"{item.Reason}: {item.Count}");

        _output.WriteLine("PER CHAIN:");

        foreach (var summary in summaries.OrderBy(x => x.FileName))
        {
            _output.WriteLine(
                $"{summary.FileName}: {summary.Rows} valid, " +
                $"{summary.Rejected.Values.Sum()} rejected");
        }
    }
    [Fact]
    public void Read_InvalidProductRow_RecordsRejection()
    {
        using var memoryStream = new MemoryStream();

        using (var archive = new ZipArchive(
            memoryStream,
            ZipArchiveMode.Create,
            true))
        {
            AddCsv(archive, "TESTCHAIN_123456789.csv",
                """
            Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
            07702,Test Store,Valid Product,00123,79,4.59,3.34
            07702,Test Store,Invalid Product,00124,79,invalid,
            """);
        }

        var reader = new KzpZipReader(
            new KzpCsvParser(),
            new KzpRowValidator());

        var result = reader.Read(memoryStream.ToArray());

        var chain = Assert.Single(result);

        Assert.Single(chain.Rows);
        Assert.Equal("Valid Product", chain.Rows[0].ProductName);
        Assert.Equal(1, chain.Rejected["Invalid retail price"]);
    }
    [Fact]
    public void Read_ArchiveWithTwoCsvFiles_ReturnsBothChains()
    {
        var archiveBytes = CreateTestArchive();

        var reader = new KzpZipReader(new KzpCsvParser(),
    new KzpRowValidator());

        var result = reader.Read(archiveBytes);

        Assert.Equal(2, result.Count);

        Assert.Contains(result, chain =>
            chain.FileName == "GSTROY_124708749");

        Assert.Contains(result, chain =>
            chain.FileName == "TESTCHAIN_123456789");

        var gStroy = result.Single(chain =>
            chain.FileName == "GSTROY_124708749");

        Assert.Single(gStroy.Rows);
        Assert.Equal("07702", gStroy.Rows[0].Ekatte);
    }

    [Fact]
    public void Read_ArchiveWithoutCsvFiles_ReturnsEmptyResult()
    {
        using var memoryStream = new MemoryStream();

        using (var archive = new ZipArchive(
            memoryStream,
            ZipArchiveMode.Create,
            true))
        {
            var entry = archive.CreateEntry("readme.txt");

            using var writer = new StreamWriter(entry.Open());
            writer.Write("Test archive");
        }

        var reader = new KzpZipReader(new KzpCsvParser(),
         new KzpRowValidator());

        var result = reader.Read(memoryStream.ToArray());

        Assert.Empty(result);
    }

    [Fact]
    public void Read_CorruptedArchive_ThrowsInvalidDataException()
    {
        var corruptedArchive = Encoding.UTF8.GetBytes(
            "This is not a valid ZIP archive.");

        var reader = new KzpZipReader(
            new KzpCsvParser(),
            new KzpRowValidator());

        Assert.Throws<InvalidDataException>(
            () => reader.Read(corruptedArchive));
    }

    private static byte[] CreateTestArchive()
    {
        using var memoryStream = new MemoryStream();

        using (var archive = new ZipArchive(
            memoryStream,
            ZipArchiveMode.Create,
            true))
        {
            AddCsv(archive, "GSTROY_124708749.csv",
                """
                Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
                07702,"GStroy, Sofia",Test Product,00123,79,4.59,3.34
                """);

            AddCsv(archive, "TESTCHAIN_123456789.csv",
                """
                Населено място,Търговски обект,Наименование на продукта,Код на продукта,Категория,Цена на дребно,Цена в промоция
                10001,Test Store,Another Product,00456,79,2.50,
                """);
        }

        return memoryStream.ToArray();
    }

    private static void AddCsv(
        ZipArchive archive,
        string fileName,
        string content)
    {
        var entry = archive.CreateEntry(fileName);

        using var stream = entry.Open();
        using var writer = new StreamWriter(
            stream,
            new UTF8Encoding(false));

        writer.Write(content);
    }
}
