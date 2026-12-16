using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

// Достъпът до базата е зад репозитории (т. 4.2.1). Реализациите са в Basket.Infrastructure/Repositories.
// В тестовете се заменят с Moq. Методите се добавят заедно с модула, който ги ползва.

public interface IPriceRepository { }

public interface IProductRepository
{
    Task<IReadOnlyList<ChainProduct>> GetAllAsync(CancellationToken ct);

    /// <summary>Записва общите продукти и новите им членове в една транзакция.</summary>
    Task SaveMatchesAsync(IReadOnlyList<MatchedGroup> groups, CancellationToken ct);

    Task<IReadOnlyList<ProductSearchResult>> SearchAsync(ProductQuery query, CancellationToken ct);
}

public interface IMatchReviewRepository
{
    Task<IReadOnlyList<MatchReview>> GetAllAsync(CancellationToken ct);

    Task AddAsync(IReadOnlyList<MatchReview> reviews, CancellationToken ct);
}

public interface IImportRunRepository { }

public interface IPromoRepository { }

public interface IStoreRepository { }

public interface IShoppingListRepository { }

public interface ISettingsRepository { }
