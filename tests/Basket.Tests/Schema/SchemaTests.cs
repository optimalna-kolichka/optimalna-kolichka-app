using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Basket.Tests.Schema;

/// <summary>Схемата съответства на т. 5.1 (Фиг. 3, Таблица 6). Не се свързва с базата.</summary>
public class SchemaTests
{
    private static AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=none")
            .Options);

    private static Microsoft.EntityFrameworkCore.Metadata.IEntityType Table(AppDbContext db, string name) =>
        db.Model.GetEntityTypes().Single(e => e.GetTableName() == name);

    [Theory]
    [InlineData("Chains")]
    [InlineData("Stores")]
    [InlineData("ChainProducts")]
    [InlineData("CanonicalProducts")]
    [InlineData("PriceIntervals")]
    [InlineData("ChainImportDays")]
    [InlineData("PromoAssessments")]
    [InlineData("MatchReviews")]
    [InlineData("ImportRuns")]
    [InlineData("AppSettings")]
    [InlineData("GeocodeCache")]
    [InlineData("ShoppingLists")]
    [InlineData("ShoppingListItems")]
    [InlineData("ShoppingListMembers")]
    public void Table_from_architecture_exists(string table)
    {
        using var db = NewContext();
        Assert.Contains(db.Model.GetEntityTypes(), e => e.GetTableName() == table);
    }

    [Fact]
    public void PriceIntervals_key_is_store_product_fromday()
    {
        using var db = NewContext();
        var key = Table(db, "PriceIntervals").FindPrimaryKey()!;
        Assert.Equal(["StoreId", "ChainProductId", "FromDay"], key.Properties.Select(p => p.Name));
    }

    [Fact]
    public void Stores_unique_by_chain_ekatte_and_object_name()
    {
        using var db = NewContext();
        Assert.Contains(Table(db, "Stores").GetIndexes(), i => i.IsUnique &&
            i.Properties.Select(p => p.Name).SequenceEqual(["ChainId", "Ekatte", "KzpObjectName"]));
    }

    [Fact]
    public void ShoppingLists_version_is_concurrency_token()
    {
        using var db = NewContext();
        Assert.True(Table(db, "ShoppingLists").FindProperty("Version")!.IsConcurrencyToken);
    }

    [Fact]
    public void Fuel_price_has_initial_value()
    {
        using var db = NewContext();
        var model = db.GetService<IDesignTimeModel>().Model;
        var seed = model.GetEntityTypes().Single(e => e.GetTableName() == "AppSettings").GetSeedData().Single();
        Assert.Equal("FuelPriceEur", seed["Key"]);
        Assert.Equal("1.30", seed["Value"]);
    }
}
