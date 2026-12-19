using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

/// <summary>
/// CRUD адаптер за списъците. За пренасочване на общи продукти
/// делегира към съществуващия ShoppingListRepository (FR-11 до FR-13).
/// </summary>
public sealed class ShoppingListStore(
    AppDbContext db,
    IShoppingListRepository existingRepository,
    ILookupNormalizer normalizer) : IShoppingListStore
{
    public Task RedirectCanonicalAsync(int fromId, int toId, CancellationToken ct)
        => existingRepository.RedirectCanonicalAsync(fromId, toId, ct);

    public async Task<ShoppingListDto?> FindAsync(int listId, CancellationToken ct)
    {
        // Една SQL заявка за реда, позициите и членството: те са от една версия.
        var list = await db.ShoppingLists.AsNoTracking().AsSingleQuery()
            .Include(l => l.Items).Include(l => l.Members)
            .SingleOrDefaultAsync(l => l.Id == listId, ct);
        if (list is null)
            return null;

        var memberIds = list.Members.Select(m => m.UserId).Append(list.OwnerId).Distinct().ToArray();
        var names = await db.Users.AsNoTracking().Where(u => memberIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.UserName ?? "", ct);

        // Собственикът е отделно поле на ShoppingLists, не ред в Members.
        // Схемата няма отделна дата на добавянето му; UnixEpoch е маркер
        // за неприложима AddedAt при синтетичния DTO на собственика.
        var members = new List<ListMemberDto>
        {
            new(list.OwnerId, names.GetValueOrDefault(list.OwnerId, ""), true, DateTimeOffset.UnixEpoch)
        };
        members.AddRange(list.Members.Where(m => m.UserId != list.OwnerId)
            .OrderBy(m => m.AddedAt).ThenBy(m => m.UserId)
            .Select(m => new ListMemberDto(m.UserId,
                names.GetValueOrDefault(m.UserId, ""), false, m.AddedAt)));

        // Обогатяваме само отговора. Имената не се дублират в базата и не
        // се приемат за достоверни от клиента при запис.
        var canonicalIds = list.Items.Where(i => i.CanonicalId.HasValue)
            .Select(i => i.CanonicalId!.Value).Distinct().ToArray();
        var chainIds = list.Items.Where(i => i.ChainProductId.HasValue)
            .Select(i => i.ChainProductId!.Value).Distinct().ToArray();
        var groups = await db.CanonicalProducts.AsNoTracking().Where(p => canonicalIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        var concrete = await (from p in db.ChainProducts.AsNoTracking()
                              join c in db.Chains.AsNoTracking() on p.ChainId equals c.Id
                              where chainIds.Contains(p.Id)
                              select new { p.Id, p.Name, p.CanonicalId, ChainName = c.Name })
            .ToDictionaryAsync(p => p.Id, ct);
        var items = list.Items.OrderBy(i => i.Id).Select(i =>
        {
            var dto = new ShoppingListItemDto(i.CanonicalId, i.ChainProductId, i.AnyEquivalent, i.Qty);
            if (i.CanonicalId is int groupId && groups.TryGetValue(groupId, out var group))
                return dto with { ProductName = group.DisplayName, Unit = group.Unit.Trim(), GroupId = groupId };
            if (i.ChainProductId is int chainId && concrete.TryGetValue(chainId, out var product))
                return dto with { ProductName = product.Name, Unit = "оп", GroupId = product.CanonicalId, ChainName = product.ChainName };
            return dto;
        }).ToArray();
        return new ShoppingListDto(list.Id, list.Name, items, members, list.Version);
    }

    public async Task<IReadOnlyList<ShoppingListSummary>> ListAsync(string userId, CancellationToken ct)
        => await Accessible(userId).AsNoTracking()
            .OrderByDescending(l => l.UpdatedAt).ThenBy(l => l.Id)
            .Select(l => new ShoppingListSummary(l.Id, l.Name, l.OwnerId == userId,
                l.Items.Count, l.UpdatedAt)).ToListAsync(ct);

    public async Task<ShoppingListDto> CreateAsync(string ownerId, string name, CancellationToken ct)
    {
        var list = new ShoppingListEntity
        {
            OwnerId = ownerId,
            Name = name,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.ShoppingLists.Add(list);
        await db.SaveChangesAsync(ct);
        return (await FindAsync(list.Id, ct))!;
    }

    public async Task<ShoppingListDto> UpdateAsync(
        int listId, string userId, UpdateListCommand command, uint expectedVersion, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Условният UPDATE на родителския ред проверява xmin с права за достъп
        // и заключва реда ДО КРАЯ на транзакцията. Така вторият запис не може
        // да стигне до промяна на позиции с остаряла версия.
        await TouchAsync(listId, userId, expectedVersion, ownerOnly: false, ct);

        await db.ShoppingLists.Where(l => l.Id == listId)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.Name, command.Name), ct);

        // Изтриването преди вмъкване предотвратява конфликт с UNIQUE индексите.
        // Всичко остава в една транзакция; при грешка старият списък се запазва.
        await db.ShoppingListItems.Where(i => i.ListId == listId).ExecuteDeleteAsync(ct);
        db.ShoppingListItems.AddRange(command.Items.Select(i => new ShoppingListItemEntity
        {
            ListId = listId,
            CanonicalId = i.CanonicalId,
            ChainProductId = i.ChainProductId,
            AnyEquivalent = i.AnyEquivalent,
            Qty = i.Qty
        }));
        await db.SaveChangesAsync(ct);

        // Четем версията от PostgreSQL, а не я увеличаваме сами.
        var current = (await FindAsync(listId, ct))!;
        await tx.CommitAsync(ct);
        return current;
    }

    public async Task DeleteAsync(int listId, string ownerId, uint expectedVersion, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await TouchAsync(listId, ownerId, expectedVersion, ownerOnly: true, ct);
        // Позициите и членовете се изтриват каскадно по съществуващата схема.
        await db.ShoppingLists.Where(l => l.Id == listId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AddMemberAsync(
        int listId, string ownerId, string memberId, uint expectedVersion, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await TouchAsync(listId, ownerId, expectedVersion, ownerOnly: true, ct);

        if (memberId != ownerId && !await db.ShoppingListMembers
            .AnyAsync(m => m.ListId == listId && m.UserId == memberId, ct))
        {
            if (!await db.Users.AnyAsync(u => u.Id == memberId, ct))
                throw new KeyNotFoundException("Потребителят не е намерен.");

            db.ShoppingListMembers.Add(new ShoppingListMemberEntity
            {
                ListId = listId,
                UserId = memberId,
                AddedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task RemoveMemberAsync(
        int listId, string requesterId, string memberId, uint expectedVersion, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // При премахване на друг член операцията е само за собственик.
        await TouchAsync(listId, requesterId, expectedVersion,
            ownerOnly: requesterId != memberId, ct);

        if (await db.ShoppingLists.AnyAsync(l => l.Id == listId && l.OwnerId == memberId, ct))
            throw new UnauthorizedAccessException("Собственикът не може да напусне списъка.");

        var removed = await db.ShoppingListMembers
            .Where(m => m.ListId == listId && m.UserId == memberId).ExecuteDeleteAsync(ct);
        if (removed == 0)
            throw new KeyNotFoundException("Членът не е намерен.");

        await tx.CommitAsync(ct);
    }

    public Task<string?> FindUserIdByNameAsync(string userName, CancellationToken ct)
    {
        var normalized = normalizer.NormalizeName(userName);
        return db.Users.AsNoTracking().Where(u => u.NormalizedUserName == normalized)
            .Select(u => u.Id).SingleOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyDictionary<int, int?>> GetChainCanonicalIdsAsync(
        IReadOnlyCollection<int> chainProductIds, CancellationToken ct)
        => await db.ChainProducts.AsNoTracking().Where(p => chainProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.CanonicalId, ct);

    public async Task<IReadOnlyDictionary<int, UnitOfMeasure>> GetCanonicalUnitsAsync(
        IReadOnlyCollection<int> canonicalIds, CancellationToken ct)
        => await db.CanonicalProducts.AsNoTracking().Where(p => canonicalIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => ParseUnit(p.Unit), ct);

    private IQueryable<ShoppingListEntity> Accessible(string userId)
        => db.ShoppingLists.Where(l => l.OwnerId == userId || l.Members.Any(m => m.UserId == userId));

    private async Task TouchAsync(
        int listId, string userId, uint expectedVersion, bool ownerOnly, CancellationToken ct)
    {
        // xmin е системна колона (IsRowVersion); EF Core превежда предиката
        // към SQL. ExecuteUpdate не проверява версията автоматично, затова
        // изрично я включваме в WHERE и проверяваме броя засегнати редове.
        var query = Accessible(userId).Where(l => l.Id == listId && l.Version == expectedVersion);
        if (ownerOnly)
            query = query.Where(l => l.OwnerId == userId);

        var now = DateTimeOffset.UtcNow;
        var affected = await query.ExecuteUpdateAsync(
            set => set.SetProperty(l => l.UpdatedAt, now), ct);
        if (affected == 1)
            return;

        // При READ COMMITTED това е нов snapshot след евентуалното изчакване.
        // Не връщаме актуалния DTO на потребител, който вече няма достъп.
        var current = await FindAsync(listId, ct);
        if (current is null || !current.Members.Any(m => m.UserId == userId))
            throw new KeyNotFoundException("Списъкът не съществува или нямате достъп.");
        if (ownerOnly && !current.Members.Any(m => m.UserId == userId && m.IsOwner))
            throw new UnauthorizedAccessException("Операцията е разрешена само за собственика.");

        throw new ConcurrencyConflictException(current);
    }

    private static UnitOfMeasure ParseUnit(string unit) => unit.Trim() switch
    {
        "кг" => UnitOfMeasure.Kg,
        "л" => UnitOfMeasure.L,
        "бр" => UnitOfMeasure.Pc,
        "оп" => UnitOfMeasure.Pack,
        _ => throw new InvalidOperationException("Непозната мерна единица.")
    };
}
