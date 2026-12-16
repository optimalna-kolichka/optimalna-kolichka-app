using Basket.Domain.Models;

namespace Basket.Infrastructure.Data.Entities;

// Таблиците от т. 5.1 (Фиг. 3, Таблица 6). Суфиксът Entity е само в C#,
// за да не се бърка с типовете от домейна; имената в базата са като в документа.

public class ChainEntity
{
    public int Id { get; set; }
    /// <summary>Името на CSV файла без разширението; завършва с ЕИК след последния „_“.</summary>
    public string Name { get; set; } = "";
    public bool IsTest { get; set; }
}

public class StoreEntity
{
    public int Id { get; set; }
    public int ChainId { get; set; }
    public string KzpObjectName { get; set; } = "";
    public string Address { get; set; } = "";
    public string Ekatte { get; set; } = "";
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public GeoStatus GeoStatus { get; set; }
}

public class ChainProductEntity
{
    public int Id { get; set; }
    public int ChainId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public short Category { get; set; }
    public string? Gtin { get; set; }
    public string? Brand { get; set; }
    public decimal? Qty { get; set; }
    public string? Unit { get; set; }
    /// <summary>NULL само докато новият продукт не е съпоставен.</summary>
    public int? CanonicalId { get; set; }
}

public class CanonicalProductEntity
{
    public int Id { get; set; }
    public string DisplayName { get; set; } = "";
    public short Category { get; set; }
    /// <summary>кг, л, бр или „оп“.</summary>
    public string Unit { get; set; } = "";
}

public class PriceIntervalEntity
{
    public int StoreId { get; set; }
    public int ChainProductId { get; set; }
    public DateOnly FromDay { get; set; }
    public DateOnly? ToDay { get; set; }
    public decimal Retail { get; set; }
    public decimal? Promo { get; set; }
}

public class ChainImportDayEntity
{
    public int ChainId { get; set; }
    public DateOnly Day { get; set; }
    public int Rows { get; set; }
}

public class PromoAssessmentEntity
{
    public int StoreId { get; set; }
    public int ChainProductId { get; set; }
    public DateOnly Day { get; set; }
    public decimal Current { get; set; }
    public decimal? P30 { get; set; }
    public decimal? Delta { get; set; }
    public bool H { get; set; }
    public PromoClass Class { get; set; }
    public double? Z { get; set; }
}

public class MatchReviewEntity
{
    public int Id { get; set; }
    public int ProductAId { get; set; }
    public int ProductBId { get; set; }
    public decimal Sim { get; set; }
    public MatchReviewStatus Status { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}

public class ImportRunEntity
{
    public DateOnly Day { get; set; }
    public ImportStatus Status { get; set; }
    /// <summary>Брой повторни опити, от 0 до 4.</summary>
    public short Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public int Chains { get; set; }
    public int Stores { get; set; }
    public int Rows { get; set; }
    /// <summary>JSON { причина: брой }.</summary>
    public string Rejected { get; set; } = "{}";
    public int StoresNoGeo { get; set; }
    public string? Error { get; set; }
}

public class AppSettingEntity
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public class GeocodeCacheEntity
{
    /// <summary>Нормализиран адрес.</summary>
    public string Query { get; set; } = "";
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class ShoppingListEntity
{
    public int Id { get; set; }
    public string OwnerId { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Обновява се при всяка промяна, за да се сменя xmin и при промяна само на позициите (т. 4.1.5).</summary>
    public DateTimeOffset UpdatedAt { get; set; }
    /// <summary>Системната колона xmin (concurrency token, FR-13).</summary>
    public uint Version { get; set; }
    public List<ShoppingListItemEntity> Items { get; set; } = [];
    public List<ShoppingListMemberEntity> Members { get; set; } = [];
}

public class ShoppingListItemEntity
{
    public int Id { get; set; }
    public int ListId { get; set; }
    public int? CanonicalId { get; set; }
    public int? ChainProductId { get; set; }
    public bool AnyEquivalent { get; set; }
    public decimal Qty { get; set; }
}

public class ShoppingListMemberEntity
{
    public int ListId { get; set; }
    public string UserId { get; set; } = "";
    public DateTimeOffset AddedAt { get; set; }
}
