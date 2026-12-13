using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

/// <summary>Списъци, позиции, членове и версия (FR-11 до FR-13, т. 4.1.5).</summary>
public interface IShoppingListService
{
    Task<ShoppingListDto> GetAsync(int listId, string userId, CancellationToken ct);

    Task<IReadOnlyList<ShoppingListSummary>> ListAsync(string userId, CancellationToken ct);

    Task<ShoppingListDto> CreateAsync(string userId, string name, CancellationToken ct);

    Task DeleteAsync(int listId, string ownerId, CancellationToken ct);

    Task<ShoppingListDto> UpdateAsync(
        int listId,
        string userId,
        UpdateListCommand cmd,
        uint expectedVersion,
        CancellationToken ct);

    Task AddMemberAsync(int listId, string ownerId, string userName, CancellationToken ct);

    Task RemoveMemberAsync(int listId, string requesterId, string memberId, CancellationToken ct);   // собственик или самият член
}
