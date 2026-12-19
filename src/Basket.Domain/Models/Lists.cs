namespace Basket.Domain.Models;

/// <summary>Позиция: точно едно от CanonicalId („всеки еквивалент“, AnyEquivalent = true) или ChainProductId (FR-11).</summary>
public record ShoppingListItemDto(int? CanonicalId, int? ChainProductId, bool AnyEquivalent, decimal Qty)
{
    // Незадължителни полета за показване; не участват при запис на позициите.
    public string? ProductName { get; init; }
    public string? Unit { get; init; }
    public int? GroupId { get; init; }
    public string? ChainName { get; init; }
}

public record ListMemberDto(string UserId, string UserName, bool IsOwner, DateTimeOffset AddedAt);

/// <summary>Version = xmin на реда в ShoppingLists (FR-13).</summary>
public record ShoppingListDto(
    int Id,
    string Name,
    IReadOnlyList<ShoppingListItemDto> Items,
    IReadOnlyList<ListMemberDto> Members,
    uint Version);

/// <summary>Кратък запис за „Моите списъци“.</summary>
public record ShoppingListSummary(int Id, string Name, bool IsOwner, int Items, DateTimeOffset UpdatedAt);

public record UpdateListCommand(string Name, IReadOnlyList<ShoppingListItemDto> Items);

/// <summary>Различна версия при запис → HTTP 409 с актуалния списък (т. 4.1.5).</summary>
public sealed class ConcurrencyConflictException(ShoppingListDto current)
    : Exception("Списъкът е променен междувременно.")
{
    public ShoppingListDto Current { get; } = current;
}

/// <summary>Невалидни позиции (повторен продукт, продукт заедно с еквивалента му, дробен брой) → HTTP 400.</summary>
public sealed class ValidationException(string errorCode, string message) : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
}
