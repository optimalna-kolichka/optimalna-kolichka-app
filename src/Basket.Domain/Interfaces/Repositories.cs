namespace Basket.Domain.Interfaces;

// Достъпът до базата е зад репозитории (т. 4.2.1). Реализациите са в Basket.Infrastructure/Repositories.
// В тестовете се заменят с Moq. Методите се добавят заедно с модула, който ги ползва.

public interface IPriceRepository { }

public interface IProductRepository { }

public interface IMatchReviewRepository { }

public interface IImportRunRepository { }

public interface IPromoRepository { }

public interface IStoreRepository { }

public interface IShoppingListRepository { }

public interface ISettingsRepository { }
