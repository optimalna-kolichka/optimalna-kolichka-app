using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

/// <summary>
/// Договор за CRUD операциите на ShoppingListService. Разширява съществуващия
/// IShoppingListRepository, за да запази договора за пренасочване на общи продукти.
/// Реализацията с EF Core се добавя заедно с ListsController.
/// </summary>
public interface IShoppingListStore : IShoppingListRepository
{
    // DTO съдържа собственика с IsOwner = true и всички поканени членове.
    Task<ShoppingListDto?> FindAsync(int listId, CancellationToken ct);

    // Заявката към базата връща само списъци на собственика/члена.
    Task<IReadOnlyList<ShoppingListSummary>> ListAsync(string userId, CancellationToken ct);

    Task<ShoppingListDto> CreateAsync(string ownerId, string name, CancellationToken ct);

    // Записите проверяват достъпа и очакваната версия атомарно.
    // При загубен достъп: KeyNotFoundException. При конфликт на версията:
    // ConcurrencyConflictException с актуалния DTO, само ако има достъп.
    Task<ShoppingListDto> UpdateAsync(
        int listId, string userId, UpdateListCommand command, uint expectedVersion, CancellationToken ct);

    Task DeleteAsync(int listId, string ownerId, uint expectedVersion, CancellationToken ct);

    Task AddMemberAsync(
        int listId, string ownerId, string memberId, uint expectedVersion, CancellationToken ct);

    Task RemoveMemberAsync(
        int listId, string requesterId, string memberId, uint expectedVersion, CancellationToken ct);

    // Търсене по потребителско име чрез нормализацията на ASP.NET Core Identity.
    Task<string?> FindUserIdByNameAsync(string userName, CancellationToken ct);

    // Ключът присъства, ако конкретният продукт съществува; стойността може да
    // е null, докато продуктът не е съпоставен с общ продукт.
    Task<IReadOnlyDictionary<int, int?>> GetChainCanonicalIdsAsync(
        IReadOnlyCollection<int> chainProductIds, CancellationToken ct);

    // Само съществуващите общи продукти с техните мерни единици.
    Task<IReadOnlyDictionary<int, UnitOfMeasure>> GetCanonicalUnitsAsync(
        IReadOnlyCollection<int> canonicalIds, CancellationToken ct);
}
