using Basket.Domain.Models;
using Basket.Domain.Snapshot;

namespace Basket.Domain.Interfaces;

// Достъпът до базата е зад репозитории (т. 4.2.1). Реализациите са в Basket.Infrastructure/Repositories.
// В тестовете се заменят с Moq. Методите се добавят заедно с модула, който ги ползва.

public interface IPriceRepository
{
    /// <summary>Последният внесен ден (ChainImportDays), както в /api/status; null без внесени дни.</summary>
    Task<DateOnly?> GetLastImportedDayAsync(CancellationToken ct);

    /// <summary>Отпечатък на внесените дни: сменя се при нов ден и при довнесена верига за същия ден.</summary>
    Task<ImportStamp> GetImportStampAsync(CancellationToken ct);

    /// <summary>Продуктите на нетестовите вериги с общия продукт и количеството (за снимката, т. 4.1.2).</summary>
    Task<IReadOnlyList<SnapshotProduct>> GetSnapshotProductsAsync(CancellationToken ct);

    /// <summary>Отворените интервали (ToDay = NULL) на нетестовите вериги, поточно, с ефективната цена.</summary>
    IAsyncEnumerable<SnapshotPrice> StreamCurrentPricesAsync(CancellationToken ct);

    /// <summary>Наименованията на общите продукти (за резултата и диагностиката).</summary>
    Task<IReadOnlyDictionary<int, string>> GetCanonicalNamesAsync(CancellationToken ct);
}

public interface IProductRepository
{
    Task<IReadOnlyList<ChainProduct>> GetAllAsync(CancellationToken ct);

    /// <summary>Категорията на всеки общ продукт по номера му.</summary>
    Task<IReadOnlyDictionary<int, short>> GetGroupCategoriesAsync(CancellationToken ct);

    /// <summary>Двата продукта и всички членове на общите им продукти.</summary>
    Task<IReadOnlyList<ChainProduct>> GetGroupsOfAsync(int productAId, int productBId, CancellationToken ct);

    /// <summary>
    /// Записва общите продукти и новите им членове в една транзакция. Ако член идва от друг общ продукт,
    /// позициите в списъците го следват, а опразненият общ продукт се маха.
    /// </summary>
    Task SaveMatchesAsync(IReadOnlyList<MatchedGroup> groups, CancellationToken ct);

    Task<IReadOnlyList<ProductSearchResult>> SearchAsync(ProductQuery query, CancellationToken ct);
}

public interface IMatchReviewRepository
{
    Task<IReadOnlyList<MatchReview>> GetAllAsync(CancellationToken ct);

    Task AddAsync(IReadOnlyList<MatchReview> reviews, CancellationToken ct);

    Task<MatchReview?> FindAsync(int id, CancellationToken ct);

    /// <summary>Двойките за администратора, най-сходните първи; без status са всички.</summary>
    Task<IReadOnlyList<MatchReviewItem>> GetQueueAsync(MatchReviewStatus? status, int limit, CancellationToken ct);

    Task<bool> HasRejectedPairAsync(IReadOnlyCollection<int> productIds, CancellationToken ct);

    /// <summary>
    /// Записва решението за чакаща двойка. С merge в същата транзакция общият продукт Remove преминава в Keep,
    /// заедно с позициите в списъците. Връща false, ако двойката междувременно е решена.
    /// </summary>
    Task<bool> DecideAsync(
        int id, MatchReviewStatus status, string adminId, (int Keep, int Remove)? merge, CancellationToken ct);
}

public interface IImportRunRepository { }

/// <summary>Price history and promotion assessments (FR-21 to FR-25; architecture 4.1.4).</summary>
public interface IPromoRepository
{
    /// <summary>
    /// The intervals of the product in the store and the import days of its chain from the first interval on.
    /// Null when the product or the store does not exist, or the store is not of the product's chain.
    /// </summary>
    Task<PriceHistorySource?> GetHistorySourceAsync(int chainProductId, int storeId, CancellationToken ct);

    /// <summary>
    /// The products and stores with a promotional price on <paramref name="day"/> whose chain was imported that day,
    /// each with its intervals up to the day and the import days of its chain up to the day.
    /// </summary>
    Task<IReadOnlyList<PromoCandidate>> GetPromoCandidatesAsync(DateOnly day, CancellationToken ct);

    /// <summary>Replaces the assessments of <paramref name="day"/> with these, in one transaction.</summary>
    Task SaveAssessmentsAsync(DateOnly day, IReadOnlyList<StoredPromoAssessment> assessments, CancellationToken ct);
}

/// <summary>Обектите и кешът на адресите (т. 4.1.2, т. 5.1: Stores, GeocodeCache).</summary>
public interface IStoreRepository
{
    /// <summary>Номерата на обектите с GeoStatus = 0 („чака“).</summary>
    Task<IReadOnlyList<int>> GetPendingStoreIdsAsync(CancellationToken ct);

    /// <summary>Данните на обекта, нужни за геокодирането; null, ако обектът не съществува.</summary>
    Task<StoreGeoTask?> GetGeoTaskAsync(int storeId, CancellationToken ct);

    /// <summary>Записва резултата от геокодирането на обекта.</summary>
    Task SetGeoResultAsync(int storeId, GeoStatus status, GeoPoint? location, CancellationToken ct);

    /// <summary>Обектите за административния отчет (FR-27), по желание само с даден GeoStatus.</summary>
    Task<IReadOnlyList<StoreAdminRow>> ListStoresAsync(GeoStatus? status, CancellationToken ct);

    /// <summary>Запис от GeocodeCache, по-нов от <paramref name="notBefore"/>; null, ако няма такъв.</summary>
    Task<CachedAddress?> GetCachedAddressAsync(string query, DateTimeOffset notBefore, CancellationToken ct);

    /// <summary>Записва или подменя адреса в GeocodeCache; location = null значи „ненамерен“.</summary>
    Task CacheAddressAsync(string query, GeoPoint? location, DateTimeOffset createdAt, CancellationToken ct);

    /// <summary>Изтрива адресите, записани преди <paramref name="before"/> (30 дни, т. 5.1).</summary>
    Task<int> DeleteCachedAddressesAsync(DateTimeOffset before, CancellationToken ct);
}

public interface IShoppingListRepository
{
    /// <summary>
    /// Позициите за общия продукт fromId минават към toId; повтарящите се стават една (FR-11, т. 5.2.3).
    /// Вика се в транзакцията на обединяването. С fromId == toId само обединява повтарящите се.
    /// </summary>
    Task RedirectCanonicalAsync(int fromId, int toId, CancellationToken ct);
}

public interface ISettingsRepository
{
    /// <summary>Цената на горивото, въведена от администратора (FR-14); null преди първото въвеждане.</summary>
    Task<decimal?> GetFuelPriceAsync(CancellationToken ct);
}
