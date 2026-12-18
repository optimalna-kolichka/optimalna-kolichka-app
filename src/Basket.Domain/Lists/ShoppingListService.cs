using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Lists;

/// <summary>
/// Правилата за списъците за пазаруване (FR-11 до FR-13).
/// Не зависи от EF Core, Identity или HTTP.
/// </summary>
public sealed class ShoppingListService(IShoppingListStore store) : IShoppingListService
{
    public const int MaxItems = 20;

    // ShoppingListItems.Qty е numeric(8,3) в PostgreSQL.
    public const decimal MaxQuantity = 99999.999m;

    public async Task<ShoppingListDto> GetAsync(int listId, string userId, CancellationToken ct)
        => await GetAccessibleAsync(listId, userId, ct);

    public Task<IReadOnlyList<ShoppingListSummary>> ListAsync(string userId, CancellationToken ct)
    {
        RequireUser(userId);
        return store.ListAsync(userId, ct);
    }

    public Task<ShoppingListDto> CreateAsync(string userId, string name, CancellationToken ct)
    {
        RequireUser(userId);
        return store.CreateAsync(userId, NormalizeName(name), ct);
    }

    public async Task DeleteAsync(int listId, string ownerId, CancellationToken ct)
    {
        var current = await GetAccessibleAsync(listId, ownerId, ct);
        RequireOwner(current, ownerId);
        await store.DeleteAsync(listId, ownerId, current.Version, ct);
    }

    public async Task<ShoppingListDto> UpdateAsync(
        int listId, string userId, UpdateListCommand cmd,
        uint expectedVersion, CancellationToken ct)
    {
        var current = await GetAccessibleAsync(listId, userId, ct);

        // Бърза проверка при вече остаряла версия. Самият запис проверява
        // версията повторно и атомарно, за да няма тихо презаписване.
        if (current.Version != expectedVersion)
            throw new ConcurrencyConflictException(current);

        if (cmd is null)
            throw Invalid("INVALID_ITEMS", "Липсват данни за промяната.");

        var name = NormalizeName(cmd.Name);
        var items = cmd.Items?.ToArray()
            ?? throw Invalid("INVALID_ITEMS", "Липсват позиции.");

        await ValidateItemsAsync(items, ct);
        return await store.UpdateAsync(
            listId, userId, new UpdateListCommand(name, items), expectedVersion, ct);
    }

    public async Task AddMemberAsync(
        int listId, string ownerId, string userName, CancellationToken ct)
    {
        var current = await GetAccessibleAsync(listId, ownerId, ct);
        RequireOwner(current, ownerId);

        if (string.IsNullOrWhiteSpace(userName))
            throw Invalid("INVALID_MEMBER_NAME", "Въведете потребителско име.");

        var memberId = await store.FindUserIdByNameAsync(userName.Trim(), ct)
            ?? throw new KeyNotFoundException("Потребителят не е намерен.");

        // Повторна покана (включително към собственика) не създава дубликат.
        if (memberId == ownerId || current.Members.Any(m => m.UserId == memberId))
            return;

        await store.AddMemberAsync(listId, ownerId, memberId, current.Version, ct);
    }

    public async Task RemoveMemberAsync(
        int listId, string requesterId, string memberId, CancellationToken ct)
    {
        var current = await GetAccessibleAsync(listId, requesterId, ct);
        var requesterIsOwner = IsOwner(current, requesterId);

        if (!requesterIsOwner && requesterId != memberId)
            throw new UnauthorizedAccessException("Само собственикът може да премахва други членове.");

        var member = current.Members.FirstOrDefault(m => m.UserId == memberId)
            ?? throw new KeyNotFoundException("Членът не е намерен.");

        if (member.IsOwner)
            throw new UnauthorizedAccessException("Собственикът не може да напусне списъка.");

        await store.RemoveMemberAsync(listId, requesterId, memberId, current.Version, ct);
    }

    private async Task<ShoppingListDto> GetAccessibleAsync(
        int listId, string userId, CancellationToken ct)
    {
        RequireUser(userId);
        var current = await store.FindAsync(listId, ct);
        if (current is null || !current.Members.Any(member => member.UserId == userId))
            throw new KeyNotFoundException("Списъкът не съществува или нямате достъп.");
        return current;
    }

    private static bool IsOwner(ShoppingListDto list, string userId)
        => list.Members.Any(member => member.UserId == userId && member.IsOwner);

    private static void RequireOwner(ShoppingListDto list, string userId)
    {
        if (!IsOwner(list, userId))
            throw new UnauthorizedAccessException("Операцията е разрешена само за собственика.");
    }

    private static void RequireUser(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new UnauthorizedAccessException("Необходимо е да влезете в профила си.");
    }

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw Invalid("INVALID_LIST_NAME", "Въведете име на списъка.");
        return name.Trim();
    }

    private async Task ValidateItemsAsync(
        IReadOnlyList<ShoppingListItemDto> items, CancellationToken ct)
    {
        if (items.Count > MaxItems)
            throw Invalid("TOO_MANY_ITEMS", "Списъкът може да съдържа най-много 20 позиции.");

        var chainIds = new HashSet<int>();
        var canonicalIds = new HashSet<int>();

        foreach (var item in items)
        {
            if (item is null)
                throw Invalid("INVALID_ITEM", "Позицията не може да е празна.");

            // Точно един идентификатор; AnyEquivalent трябва да съответства.
            if (item.AnyEquivalent
                ? item.CanonicalId is not > 0 || item.ChainProductId is not null
                : item.ChainProductId is not > 0 || item.CanonicalId is not null)
                throw Invalid("INVALID_ITEM", "Изберете конкретен продукт или всеки еквивалент.");

            if (item.Qty <= 0 || item.Qty > MaxQuantity ||
                decimal.Round(item.Qty, 3) != item.Qty)
                throw Invalid("INVALID_QUANTITY",
                    "Количеството трябва да е положително, до 99999,999 и с най-много 3 десетични знака.");

            if (item.AnyEquivalent)
            {
                if (!canonicalIds.Add(item.CanonicalId!.Value))
                    throw Invalid("DUPLICATE_ITEM", "Общият продукт вече е в списъка.");
            }
            else
            {
                // Конкретният продукт винаги се купува в цели опаковки.
                if (decimal.Truncate(item.Qty) != item.Qty)
                    throw Invalid("INVALID_QUANTITY", "Броят опаковки трябва да е цяло число.");

                if (!chainIds.Add(item.ChainProductId!.Value))
                    throw Invalid("DUPLICATE_ITEM", "Конкретният продукт вече е в списъка.");
            }
        }

        // Празният списък е допустим. Не правим излишни заявки към каталога.
        IReadOnlyDictionary<int, int?> chains = new Dictionary<int, int?>();
        IReadOnlyDictionary<int, UnitOfMeasure> units = new Dictionary<int, UnitOfMeasure>();

        if (chainIds.Count > 0)
            chains = await store.GetChainCanonicalIdsAsync(chainIds, ct);
        if (canonicalIds.Count > 0)
            units = await store.GetCanonicalUnitsAsync(canonicalIds, ct);

        foreach (var chainId in chainIds)
        {
            if (!chains.TryGetValue(chainId, out var canonicalId))
                throw Invalid("PRODUCT_NOT_FOUND", "Конкретният продукт не съществува.");
            if (canonicalId is int groupId && canonicalIds.Contains(groupId))
                throw Invalid("CONFLICTING_ITEMS",
                    "Не можете да добавите конкретен продукт и всеки негов еквивалент едновременно.");
        }

        foreach (var item in items.Where(i => i.AnyEquivalent))
        {
            if (!units.TryGetValue(item.CanonicalId!.Value, out var unit))
                throw Invalid("PRODUCT_NOT_FOUND", "Общият продукт не съществува.");

            if (unit is not (UnitOfMeasure.Kg or UnitOfMeasure.L or UnitOfMeasure.Pc))
                throw Invalid("INVALID_EQUIVALENT",
                    "Всеки еквивалент е допустим само за общ продукт с единица кг, л или бр.");

            if (unit == UnitOfMeasure.Pc && decimal.Truncate(item.Qty) != item.Qty)
                throw Invalid("INVALID_QUANTITY", "Количеството в бройки трябва да е цяло число.");
        }
    }

    private static ValidationException Invalid(string code, string message) => new(code, message);
}
