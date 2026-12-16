using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

// Достъпът до базата е зад репозитории (т. 4.2.1). Реализациите са в Basket.Infrastructure/Repositories.
// В тестовете се заменят с Moq. Методите се добавят заедно с модула, който ги ползва.

public interface IPriceRepository { }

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

public interface IPromoRepository { }

public interface IStoreRepository { }

public interface IShoppingListRepository
{
    /// <summary>
    /// Позициите за общия продукт fromId минават към toId; повтарящите се стават една (FR-11, т. 5.2.3).
    /// Вика се в транзакцията на обединяването. С fromId == toId само обединява повтарящите се.
    /// </summary>
    Task RedirectCanonicalAsync(int fromId, int toId, CancellationToken ct);
}

public interface ISettingsRepository { }
