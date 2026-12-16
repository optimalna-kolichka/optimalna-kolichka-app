using Basket.Infrastructure.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Data;

/// <summary>Схемата от т. 5.1 на архитектурния проект (Фиг. 3, Таблица 6). Всяка промяна идва с миграция.</summary>
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<ChainEntity> Chains => Set<ChainEntity>();
    public DbSet<StoreEntity> Stores => Set<StoreEntity>();
    public DbSet<ChainProductEntity> ChainProducts => Set<ChainProductEntity>();
    public DbSet<CanonicalProductEntity> CanonicalProducts => Set<CanonicalProductEntity>();
    public DbSet<PriceIntervalEntity> PriceIntervals => Set<PriceIntervalEntity>();
    public DbSet<ChainImportDayEntity> ChainImportDays => Set<ChainImportDayEntity>();
    public DbSet<PromoAssessmentEntity> PromoAssessments => Set<PromoAssessmentEntity>();
    public DbSet<MatchReviewEntity> MatchReviews => Set<MatchReviewEntity>();
    public DbSet<ImportRunEntity> ImportRuns => Set<ImportRunEntity>();
    public DbSet<AppSettingEntity> AppSettings => Set<AppSettingEntity>();
    public DbSet<GeocodeCacheEntity> GeocodeCache => Set<GeocodeCacheEntity>();
    public DbSet<ShoppingListEntity> ShoppingLists => Set<ShoppingListEntity>();
    public DbSet<ShoppingListItemEntity> ShoppingListItems => Set<ShoppingListItemEntity>();
    public DbSet<ShoppingListMemberEntity> ShoppingListMembers => Set<ShoppingListMemberEntity>();
    public DbSet<StoreImportDayEntity> StoreImportDays => Set<StoreImportDayEntity>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b); // таблиците на Identity

        b.HasPostgresExtension("pg_trgm");

        b.Entity<ChainEntity>(e =>
        {
            e.ToTable("Chains");
            e.Property(x => x.Name).IsRequired();
            // UNIQUE индексът по ЕИК (изваден от Name като низ, с водещите нули) е израз
            // и се добавя в миграцията с migrationBuilder.Sql(...).
        });

        b.Entity<StoreEntity>(e =>
        {
            e.ToTable("Stores", t => t.HasCheckConstraint("CK_Stores_GeoStatus", "\"GeoStatus\" BETWEEN 0 AND 2"));
            e.Property(x => x.Ekatte).HasColumnType("char(5)");
            e.Property(x => x.GeoStatus).HasConversion<short>();
            e.HasIndex(x => new { x.ChainId, x.Ekatte, x.KzpObjectName }).IsUnique();
            e.HasIndex(x => new { x.Lat, x.Lon }).HasFilter("\"GeoStatus\" = 1");
            e.HasOne<ChainEntity>().WithMany().HasForeignKey(x => x.ChainId);
        });

        b.Entity<ChainProductEntity>(e =>
        {
            e.ToTable("ChainProducts", t =>
                t.HasCheckConstraint("CK_ChainProducts_Category", "\"Category\" BETWEEN 1 AND 101"));
            e.Property(x => x.Gtin).HasColumnType("char(13)");
            e.Property(x => x.Unit).HasColumnType("char(2)");
            e.HasIndex(x => new { x.ChainId, x.Code }).IsUnique();
            e.HasIndex(x => x.Gtin);
            e.HasIndex(x => x.Name).HasMethod("gin").HasOperators("gin_trgm_ops"); // FR-07
            e.HasOne<ChainEntity>().WithMany().HasForeignKey(x => x.ChainId);
            e.HasOne<CanonicalProductEntity>().WithMany().HasForeignKey(x => x.CanonicalId);
        });

        b.Entity<CanonicalProductEntity>(e =>
        {
            e.ToTable("CanonicalProducts", t =>
                t.HasCheckConstraint("CK_CanonicalProducts_Unit", "\"Unit\" IN ('кг', 'л', 'бр', 'оп')"));
            e.Property(x => x.Unit).HasColumnType("char(2)");
        });

        b.Entity<PriceIntervalEntity>(e =>
        {
            e.ToTable("PriceIntervals", t =>
            {
                t.HasCheckConstraint("CK_PriceIntervals_Days", "\"ToDay\" IS NULL OR \"ToDay\" >= \"FromDay\"");
                t.HasCheckConstraint("CK_PriceIntervals_Retail", "\"Retail\" > 0");
                t.HasCheckConstraint("CK_PriceIntervals_Promo", "\"Promo\" IS NULL OR \"Promo\" > 0");
            });
            e.HasKey(x => new { x.StoreId, x.ChainProductId, x.FromDay });
            e.Property(x => x.Retail).HasColumnType("numeric(10,2)");
            e.Property(x => x.Promo).HasColumnType("numeric(10,2)");
            e.HasIndex(x => new { x.StoreId, x.ChainProductId }).HasFilter("\"ToDay\" IS NULL");
            e.HasOne<StoreEntity>().WithMany().HasForeignKey(x => x.StoreId);
            e.HasOne<ChainProductEntity>().WithMany().HasForeignKey(x => x.ChainProductId);
        });

        b.Entity<ChainImportDayEntity>(e =>
        {
            e.ToTable("ChainImportDays");
            e.HasKey(x => new { x.ChainId, x.Day });
            e.HasOne<ChainEntity>().WithMany().HasForeignKey(x => x.ChainId);
        });

        b.Entity<PromoAssessmentEntity>(e =>
        {
            e.ToTable("PromoAssessments", t =>
            {
                t.HasCheckConstraint("CK_PromoAssessments_Delta", "\"Delta\" IS NULL OR \"Delta\" >= -99.9999");
                t.HasCheckConstraint("CK_PromoAssessments_Class", "\"Class\" BETWEEN 1 AND 5");
            });
            e.HasKey(x => new { x.StoreId, x.ChainProductId, x.Day });
            e.Property(x => x.Current).HasColumnType("numeric(10,2)");
            e.Property(x => x.P30).HasColumnType("numeric(10,2)");
            e.Property(x => x.Delta).HasColumnType("numeric(6,4)");
            e.Property(x => x.Class).HasConversion<short>();
            e.HasOne<StoreEntity>().WithMany().HasForeignKey(x => x.StoreId);
            e.HasOne<ChainProductEntity>().WithMany().HasForeignKey(x => x.ChainProductId);
        });

        b.Entity<MatchReviewEntity>(e =>
        {
            e.ToTable("MatchReviews", t =>
            {
                t.HasCheckConstraint("CK_MatchReviews_Order", "\"ProductAId\" < \"ProductBId\"");
                t.HasCheckConstraint("CK_MatchReviews_Status", "\"Status\" BETWEEN 0 AND 2");
            });
            e.Property(x => x.Sim).HasColumnType("numeric(4,3)");
            e.Property(x => x.Status).HasConversion<short>();
            e.HasIndex(x => new { x.ProductAId, x.ProductBId }).IsUnique();
            e.HasOne<ChainProductEntity>().WithMany().HasForeignKey(x => x.ProductAId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ChainProductEntity>().WithMany().HasForeignKey(x => x.ProductBId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.DecidedBy).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<StoreImportDayEntity>(e =>
        {
            e.ToTable("StoreImportDays");
            e.HasKey(x => new { x.StoreId, x.Day });
            e.HasOne<StoreEntity>()
                .WithMany()
                .HasForeignKey(x => x.StoreId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.Day);
        });
        b.Entity<ImportRunEntity>(e =>
        {
            e.ToTable("ImportRuns", t =>
            {
                t.HasCheckConstraint("CK_ImportRuns_Attempts", "\"Attempts\" BETWEEN 0 AND 4");
                t.HasCheckConstraint("CK_ImportRuns_Status", "\"Status\" BETWEEN 0 AND 3");
            });
            e.HasKey(x => x.Day);
            e.Property(x => x.Status).HasConversion<short>();
            e.Property(x => x.Rejected).HasColumnType("jsonb");
        });

        b.Entity<AppSettingEntity>(e =>
        {
            e.ToTable("AppSettings");
            e.HasKey(x => x.Key);
            e.HasData(new AppSettingEntity { Key = "FuelPriceEur", Value = "1.30" }); // начален ред (Таблица 6)
        });

        b.Entity<GeocodeCacheEntity>(e =>
        {
            e.ToTable("GeocodeCache");
            e.HasKey(x => x.Query);
        });

        b.Entity<ShoppingListEntity>(e =>
        {
            e.ToTable("ShoppingLists");
            e.Property(x => x.Name).IsRequired();
            e.Property(x => x.Version).IsRowVersion(); // Npgsql → xmin
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Members).WithOne().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.OwnerId);
        });

        b.Entity<ShoppingListItemEntity>(e =>
        {
            e.ToTable("ShoppingListItems", t =>
            {
                t.HasCheckConstraint("CK_ShoppingListItems_OneProduct",
                    "(\"CanonicalId\" IS NULL) <> (\"ChainProductId\" IS NULL)");
                t.HasCheckConstraint("CK_ShoppingListItems_AnyEquivalent",
                    "\"AnyEquivalent\" = (\"CanonicalId\" IS NOT NULL)");
                t.HasCheckConstraint("CK_ShoppingListItems_Qty", "\"Qty\" > 0");
            });
            e.Property(x => x.Qty).HasColumnType("numeric(8,3)");
            e.HasIndex(x => new { x.ListId, x.CanonicalId }).IsUnique();
            e.HasIndex(x => new { x.ListId, x.ChainProductId }).IsUnique();
            e.HasOne<CanonicalProductEntity>().WithMany().HasForeignKey(x => x.CanonicalId);
            e.HasOne<ChainProductEntity>().WithMany().HasForeignKey(x => x.ChainProductId);
        });

        b.Entity<ShoppingListMemberEntity>(e =>
        {
            e.ToTable("ShoppingListMembers");
            e.HasKey(x => new { x.ListId, x.UserId });
            e.HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        });
    }
}
