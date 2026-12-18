using Basket.Domain.Interfaces;
using Basket.Domain.Lists;
using Basket.Domain.Models;
using Moq;

namespace Basket.Tests.Lists;

public sealed class ShoppingListServiceTests
{
    private const int ListId = 7;
    private const uint Version = 41;
    private const string Owner = "owner";
    private const string Member = "member";
    private const string OtherMember = "other-member";
    private const string Stranger = "stranger";
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly Mock<IShoppingListStore> _store = new(MockBehavior.Strict);
    private ShoppingListService Service => new(_store.Object);

    private static ShoppingListDto Current() => new(
        ListId, "Седмично пазаруване", [],
        [
            new(Owner, "owner-name", true, DateTimeOffset.UnixEpoch),
            new(Member, "member-name", false, DateTimeOffset.UnixEpoch),
            new(OtherMember, "other-name", false, DateTimeOffset.UnixEpoch)
        ], Version);

    private ShoppingListDto ArrangeCurrent()
    {
        var current = Current();
        _store.Setup(s => s.FindAsync(ListId, Ct)).ReturnsAsync(current);
        return current;
    }

    private void ArrangeCatalog()
    {
        _store.Setup(s => s.GetChainCanonicalIdsAsync(It.IsAny<IReadOnlyCollection<int>>(), Ct))
            .ReturnsAsync((IReadOnlyDictionary<int, int?>)new Dictionary<int, int?>
            {
                [11] = 100, [12] = 100, [13] = 200, [14] = null
            });

        _store.Setup(s => s.GetCanonicalUnitsAsync(It.IsAny<IReadOnlyCollection<int>>(), Ct))
            .ReturnsAsync((IReadOnlyDictionary<int, UnitOfMeasure>)new Dictionary<int, UnitOfMeasure>
            {
                [100] = UnitOfMeasure.L, [200] = UnitOfMeasure.Kg,
                [300] = UnitOfMeasure.Pc, [400] = UnitOfMeasure.Pack
            });
    }

    private static ShoppingListItemDto Concrete(int id = 11, decimal qty = 1)
        => new(null, id, false, qty);

    private static ShoppingListItemDto Equivalent(int id = 100, decimal qty = 1)
        => new(id, null, true, qty);

    private async Task AssertInvalidUpdate(string code, params ShoppingListItemDto[] items)
    {
        ArrangeCurrent();
        ArrangeCatalog();
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            Service.UpdateAsync(ListId, Owner, new("Списък", items), Version, Ct));
        Assert.Equal(code, error.ErrorCode);
        _store.Verify(s => s.UpdateAsync(
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<UpdateListCommand>(),
            It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(Owner)]
    [InlineData(Member)]
    public async Task GetAsync_OwnerOrMember_CanRead(string userId)
    {
        var current = ArrangeCurrent();
        Assert.Same(current, await Service.GetAsync(ListId, userId, Ct));
    }

    [Fact]
    public async Task GetAsync_Stranger_GetsNotFound()
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Service.GetAsync(ListId, Stranger, Ct));
    }

    [Fact]
    public async Task GetAsync_MissingList_GetsNotFound()
    {
        _store.Setup(s => s.FindAsync(ListId, Ct)).ReturnsAsync((ShoppingListDto?)null);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Service.GetAsync(ListId, Owner, Ct));
    }

    [Fact]
    public async Task ListAsync_RequestsOnlyCurrentUsersLists()
    {
        IReadOnlyList<ShoppingListSummary> summaries =
            [new(ListId, "Списък", false, 0, DateTimeOffset.UnixEpoch)];
        _store.Setup(s => s.ListAsync(Member, Ct)).ReturnsAsync(summaries);
        Assert.Same(summaries, await Service.ListAsync(Member, Ct));
    }

    [Fact]
    public async Task CreateAsync_TrimsName_AndCreatesEmptyList()
    {
        var created = Current() with { Name = "Нов списък" };
        _store.Setup(s => s.CreateAsync(Owner, "Нов списък", Ct)).ReturnsAsync(created);
        var result = await Service.CreateAsync(Owner, "  Нов списък  ", Ct);
        Assert.Equal("Нов списък", result.Name);
        Assert.Empty(result.Items);
        _store.Verify(s => s.CreateAsync(Owner, "Нов списък", Ct), Times.Once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public async Task CreateAsync_EmptyName_IsInvalid(string? name)
    {
        var error = await Assert.ThrowsAsync<ValidationException>(
            () => Service.CreateAsync(Owner, name!, Ct));
        Assert.Equal("INVALID_LIST_NAME", error.ErrorCode);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ListAsync_Anonymous_IsDenied()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service.ListAsync("", Ct));
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DeleteAsync_Owner_CanDelete()
    {
        ArrangeCurrent();
        _store.Setup(s => s.DeleteAsync(ListId, Owner, Version, Ct)).Returns(Task.CompletedTask);
        await Service.DeleteAsync(ListId, Owner, Ct);
        _store.Verify(s => s.DeleteAsync(ListId, Owner, Version, Ct), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_Member_IsForbidden()
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Service.DeleteAsync(ListId, Member, Ct));
    }

    [Fact]
    public async Task DeleteAsync_Stranger_GetsNotFound()
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.DeleteAsync(ListId, Stranger, Ct));
    }

    [Theory]
    [InlineData(Owner)]
    [InlineData(Member)]
    public async Task UpdateAsync_OwnerOrMember_CanRenameAndSaveEmptyList(string userId)
    {
        var current = ArrangeCurrent();
        var updated = current with { Name = "Променен", Version = Version + 1 };
        _store.Setup(s => s.UpdateAsync(ListId, userId,
            It.Is<UpdateListCommand>(c => c.Name == "Променен" && c.Items.Count == 0),
            Version, Ct)).ReturnsAsync(updated);

        var result = await Service.UpdateAsync(ListId, userId, new("  Променен  ", []), Version, Ct);
        Assert.Equal("Променен", result.Name);
        Assert.Equal(Version + 1, result.Version);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task UpdateAsync_ValidItems_IncludingTwoConcreteFromSameGroup()
    {
        var current = ArrangeCurrent();
        ArrangeCatalog();
        ShoppingListItemDto[] items = [Concrete(11, 2), Concrete(12), Equivalent(200, 1.25m), Equivalent(300, 3), Concrete(14)];
        var updated = current with { Items = items, Version = Version + 1 };
        _store.Setup(s => s.UpdateAsync(ListId, Member,
            It.Is<UpdateListCommand>(c => c.Items.SequenceEqual(items)),
            Version, Ct)).ReturnsAsync(updated);

        var result = await Service.UpdateAsync(ListId, Member, new("Списък", items), Version, Ct);
        Assert.Equal(items, result.Items.ToArray());
        _store.Verify(s => s.GetChainCanonicalIdsAsync(
            It.Is<IReadOnlyCollection<int>>(ids => ids.Count == 3 && ids.Contains(11) && ids.Contains(12) && ids.Contains(14)), Ct), Times.Once);
        _store.Verify(s => s.GetCanonicalUnitsAsync(
            It.Is<IReadOnlyCollection<int>>(ids => ids.Count == 2 && ids.Contains(200) && ids.Contains(300)), Ct), Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_Exactly20Items_IsAllowed()
    {
        var current = ArrangeCurrent();
        var items = Enumerable.Range(1, 20).Select(id => Concrete(id)).ToArray();
        _store.Setup(s => s.GetChainCanonicalIdsAsync(It.IsAny<IReadOnlyCollection<int>>(), Ct))
            .ReturnsAsync((IReadOnlyDictionary<int, int?>)items.ToDictionary(i => i.ChainProductId!.Value, _ => (int?)null));
        var updated = current with { Items = items, Version = Version + 1 };
        _store.Setup(s => s.UpdateAsync(ListId, Owner, It.IsAny<UpdateListCommand>(), Version, Ct))
            .ReturnsAsync(updated);

        Assert.Equal(20, (await Service.UpdateAsync(ListId, Owner, new("Списък", items), Version, Ct)).Items.Count);
    }

    [Fact]
    public Task UpdateAsync_MoreThan20Items_IsInvalid()
        => AssertInvalidUpdate("TOO_MANY_ITEMS", Enumerable.Range(1, 21).Select(id => Concrete(id)).ToArray());

    [Fact]
    public Task UpdateAsync_DuplicateConcrete_IsInvalid()
        => AssertInvalidUpdate("DUPLICATE_ITEM", Concrete(), Concrete());

    [Fact]
    public Task UpdateAsync_DuplicateEquivalent_IsInvalid()
        => AssertInvalidUpdate("DUPLICATE_ITEM", Equivalent(), Equivalent());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task UpdateAsync_ConcreteAndItsEquivalent_IsInvalidRegardlessOfOrder(bool reverse)
        => AssertInvalidUpdate("CONFLICTING_ITEMS",
            reverse ? [Equivalent(), Concrete()] : [Concrete(), Equivalent()]);

    [Fact]
    public Task UpdateAsync_EquivalentWithPackUnit_IsInvalid()
        => AssertInvalidUpdate("INVALID_EQUIVALENT", Equivalent(400));

    [Fact]
    public Task UpdateAsync_FractionalConcrete_IsInvalid()
        => AssertInvalidUpdate("INVALID_QUANTITY", Concrete(qty: 1.5m));

    [Fact]
    public Task UpdateAsync_FractionalPieces_IsInvalid()
        => AssertInvalidUpdate("INVALID_QUANTITY", Equivalent(300, 1.5m));

    [Fact]
    public Task UpdateAsync_FractionalLitres_AreAllowed()
        => AssertValidEquivalent(Equivalent(100, 0.125m));

    private async Task AssertValidEquivalent(ShoppingListItemDto item)
    {
        var current = ArrangeCurrent();
        ArrangeCatalog();
        var updated = current with { Items = [item], Version = Version + 1 };
        _store.Setup(s => s.UpdateAsync(ListId, Owner, It.IsAny<UpdateListCommand>(), Version, Ct))
            .ReturnsAsync(updated);
        var result = await Service.UpdateAsync(ListId, Owner, new("Списък", [item]), Version, Ct);
        Assert.Equal(item, Assert.Single(result.Items));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100000)]
    [InlineData(0.0001)]
    public Task UpdateAsync_InvalidQuantity_IsRejected(double quantity)
        => AssertInvalidUpdate("INVALID_QUANTITY", Equivalent(qty: (decimal)quantity));

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(100, 11, true)]
    [InlineData(100, null, false)]
    [InlineData(null, 11, true)]
    [InlineData(0, null, true)]
    [InlineData(null, -1, false)]
    public Task UpdateAsync_InvalidProductIdentity_IsRejected(int? canonical, int? chain, bool anyEquivalent)
        => AssertInvalidUpdate("INVALID_ITEM", new ShoppingListItemDto(canonical, chain, anyEquivalent, 1));

    [Fact]
    public Task UpdateAsync_NullItem_IsRejected()
        => AssertInvalidUpdate("INVALID_ITEM", new ShoppingListItemDto[] { null! });

    [Fact]
    public Task UpdateAsync_UnknownChainProduct_IsRejected()
        => AssertInvalidUpdate("PRODUCT_NOT_FOUND", Concrete(999));

    [Fact]
    public Task UpdateAsync_UnknownCanonicalProduct_IsRejected()
        => AssertInvalidUpdate("PRODUCT_NOT_FOUND", Equivalent(999));

    [Fact]
    public async Task UpdateAsync_BlankName_IsRejected()
    {
        ArrangeCurrent();
        var error = await Assert.ThrowsAsync<ValidationException>(
            () => Service.UpdateAsync(ListId, Owner, new("  ", []), Version, Ct));
        Assert.Equal("INVALID_LIST_NAME", error.ErrorCode);
    }

    [Fact]
    public async Task UpdateAsync_NullItems_IsRejected()
    {
        ArrangeCurrent();
        var error = await Assert.ThrowsAsync<ValidationException>(
            () => Service.UpdateAsync(ListId, Owner, new("Списък", null!), Version, Ct));
        Assert.Equal("INVALID_ITEMS", error.ErrorCode);
    }

    [Fact]
    public async Task UpdateAsync_Stranger_GetsNotFoundEvenWithStaleVersion()
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.UpdateAsync(ListId, Stranger, new("Списък", []), 1, Ct));
    }

    [Fact]
    public async Task UpdateAsync_StaleVersion_ReturnsCurrentListWithoutWriting()
    {
        var current = ArrangeCurrent();
        var conflict = await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => Service.UpdateAsync(ListId, Member, new("Моята промяна", []), Version - 1, Ct));

        Assert.Same(current, conflict.Current);
        _store.Verify(s => s.UpdateAsync(
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<UpdateListCommand>(),
            It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_ConflictDuringWrite_PropagatesLatestList()
    {
        var current = ArrangeCurrent();
        var latest = current with { Version = Version + 1, Name = "Чуждата промяна" };
        _store.Setup(s => s.UpdateAsync(ListId, Member, It.IsAny<UpdateListCommand>(), Version, Ct))
            .ThrowsAsync(new ConcurrencyConflictException(latest));

        var conflict = await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => Service.UpdateAsync(ListId, Member, new("Моята промяна", []), Version, Ct));
        Assert.Same(latest, conflict.Current);
    }

    [Fact]
    public async Task AddMemberAsync_Owner_InvitesByUsername()
    {
        ArrangeCurrent();
        _store.Setup(s => s.FindUserIdByNameAsync("new-user", Ct)).ReturnsAsync("new-id");
        _store.Setup(s => s.AddMemberAsync(ListId, Owner, "new-id", Version, Ct))
            .Returns(Task.CompletedTask);

        await Service.AddMemberAsync(ListId, Owner, "  new-user  ", Ct);

        _store.Verify(s => s.AddMemberAsync(ListId, Owner, "new-id", Version, Ct), Times.Once);
    }

    [Fact]
    public async Task AddMemberAsync_Member_IsForbidden()
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Service.AddMemberAsync(ListId, Member, "new-user", Ct));
    }

    [Fact]
    public async Task AddMemberAsync_Stranger_GetsNotFound()
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.AddMemberAsync(ListId, Stranger, "new-user", Ct));
    }

    [Fact]
    public async Task AddMemberAsync_UnknownUser_GetsNotFound()
    {
        ArrangeCurrent();
        _store.Setup(s => s.FindUserIdByNameAsync("unknown", Ct)).ReturnsAsync((string?)null);
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.AddMemberAsync(ListId, Owner, "unknown", Ct));
    }

    [Fact]
    public async Task AddMemberAsync_BlankName_IsInvalid()
    {
        ArrangeCurrent();
        var error = await Assert.ThrowsAsync<ValidationException>(
            () => Service.AddMemberAsync(ListId, Owner, "  ", Ct));
        Assert.Equal("INVALID_MEMBER_NAME", error.ErrorCode);
    }

    [Theory]
    [InlineData(Owner)]
    [InlineData(Member)]
    public async Task AddMemberAsync_ExistingMember_DoesNotDuplicate(string memberId)
    {
        ArrangeCurrent();
        _store.Setup(s => s.FindUserIdByNameAsync("existing", Ct)).ReturnsAsync(memberId);
        await Service.AddMemberAsync(ListId, Owner, "existing", Ct);

        _store.Verify(s => s.AddMemberAsync(
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(Owner, Member)]
    [InlineData(Member, Member)]
    public async Task RemoveMemberAsync_OwnerOrSelf_CanRemove(string requester, string target)
    {
        ArrangeCurrent();
        _store.Setup(s => s.RemoveMemberAsync(ListId, requester, target, Version, Ct))
            .Returns(Task.CompletedTask);

        await Service.RemoveMemberAsync(ListId, requester, target, Ct);

        _store.Verify(s => s.RemoveMemberAsync(ListId, requester, target, Version, Ct), Times.Once);
    }

    [Theory]
    [InlineData(Member, OtherMember)]
    [InlineData(Member, Owner)]
    [InlineData(Owner, Owner)]
    public async Task RemoveMemberAsync_ForbiddenOperation_IsDenied(string requester, string target)
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Service.RemoveMemberAsync(ListId, requester, target, Ct));
    }

    [Fact]
    public async Task RemoveMemberAsync_UnknownMember_GetsNotFound()
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.RemoveMemberAsync(ListId, Owner, "unknown", Ct));
    }

    [Fact]
    public async Task RemoveMemberAsync_Stranger_GetsNotFound()
    {
        ArrangeCurrent();
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.RemoveMemberAsync(ListId, Stranger, Member, Ct));
    }
}
