using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

public sealed class ProductRepository(AppDbContext db, IShoppingListRepository lists) : IProductRepository
{
    private const string Pack = "оп";

    public async Task<IReadOnlyList<ChainProduct>> GetAllAsync(CancellationToken ct)
    {
        var rows = await db.ChainProducts.AsNoTracking().ToListAsync(ct);
        return rows.ConvertAll(ToDomain);
    }

    public async Task<IReadOnlyDictionary<int, short>> GetGroupCategoriesAsync(CancellationToken ct)
        => await db.CanonicalProducts.ToDictionaryAsync(c => c.Id, c => c.Category, ct);

    public async Task<IReadOnlyList<ChainProduct>> GetGroupsOfAsync(int productAId, int productBId, CancellationToken ct)
    {
        var pair = db.ChainProducts.Where(p => p.Id == productAId || p.Id == productBId);
        var rows = await db.ChainProducts.AsNoTracking()
            .Where(p => p.Id == productAId || p.Id == productBId || pair.Any(x => x.CanonicalId == p.CanonicalId))
            .ToListAsync(ct);
        return rows.ConvertAll(ToDomain);
    }

    public async Task SaveMatchesAsync(IReadOnlyList<MatchedGroup> groups, CancellationToken ct)
    {
        try
        {
            await SaveAsync(groups, ct);
        }
        catch
        {
            // Отказаният запис остава в паметта и следващият SaveChangesAsync в същия обхват би го пратил наново.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task SaveAsync(IReadOnlyList<MatchedGroup> groups, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var added = groups.Where(g => g.CanonicalId is null).ToDictionary(g => g, g => new CanonicalProductEntity
        {
            DisplayName = g.DisplayName,
            Category = g.Category,
            Unit = UnitText(g.Unit),
        });
        db.CanonicalProducts.AddRange(added.Values);
        await db.SaveChangesAsync(ct); // номерата са нужни за членовете

        var memberIds = groups.SelectMany(g => g.NewMembers).Select(p => p.Id).ToArray();
        var rows = await db.ChainProducts.Where(p => memberIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var moves = new List<(int From, int To)>();
        foreach (var group in groups)
        {
            var canonicalId = group.CanonicalId ?? added[group].Id;
            foreach (var member in group.NewMembers)
            {
                var row = rows[member.Id];
                row.Gtin = member.Gtin;
                row.Brand = member.Brand;
                row.Qty = member.Qty;
                row.Unit = member.Unit is { } unit ? UnitText(unit) : null;
                if (row.CanonicalId is { } previous && previous != canonicalId)
                    moves.Add((previous, canonicalId));
                row.CanonicalId = canonicalId;
            }
        }
        await db.SaveChangesAsync(ct);

        // Единицата на съществуващ общ продукт се сменя само веднъж: от „оп“ с първото разпознато количество.
        foreach (var byUnit in groups
            .Where(g => g.CanonicalId is not null && g.Unit != UnitOfMeasure.Pack)
            .GroupBy(g => UnitText(g.Unit), g => g.CanonicalId!.Value))
        {
            var ids = byUnit.ToArray();
            await db.CanonicalProducts.Where(c => ids.Contains(c.Id) && c.Unit == Pack)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.Unit, byUnit.Key), ct);
        }

        foreach (var from in moves.GroupBy(m => m.From, m => m.To))
        {
            var targets = from.Distinct().ToArray();
            if (!await db.ChainProducts.AnyAsync(p => p.CanonicalId == from.Key, ct))
            {
                // „2 кг“ в списък не бива да стане „2 оп“: без общ продукт със същата единица празният остава за списъците.
                var units = await db.CanonicalProducts.AsNoTracking()
                    .Where(c => c.Id == from.Key || targets.Contains(c.Id))
                    .ToDictionaryAsync(c => c.Id, c => c.Unit.TrimEnd(), ct); // char(2) допълва „л“ с интервал
                var target = Array.Find(targets, t => units[t] == units[from.Key] || units[from.Key] == Pack);
                if (target != 0) // номерата започват от 1
                {
                    await lists.RedirectCanonicalAsync(from.Key, target, ct);
                    await db.CanonicalProducts.Where(c => c.Id == from.Key).ExecuteDeleteAsync(ct);
                }
            }
            foreach (var to in targets)
                await lists.RedirectCanonicalAsync(to, to, ct);
        }

        await transaction.CommitAsync(ct);
    }

    public Task<IReadOnlyList<ProductSearchResult>> SearchAsync(ProductQuery query, CancellationToken ct)
        => ProductSearch.SearchAsync(db, query, ct);

    private static ChainProduct ToDomain(ChainProductEntity p) => new(
        p.Id, p.ChainId, p.Code, p.Name, p.Category, p.Gtin, p.Brand, p.Qty, ParseUnit(p.Unit), p.CanonicalId);

    private static string UnitText(UnitOfMeasure unit) => unit switch
    {
        UnitOfMeasure.Kg => "кг",
        UnitOfMeasure.L => "л",
        UnitOfMeasure.Pc => "бр",
        _ => Pack,
    };

    // char(2) допълва „л“ с интервал.
    private static UnitOfMeasure? ParseUnit(string? text) => text?.TrimEnd() switch
    {
        null => null,
        "кг" => UnitOfMeasure.Kg,
        "л" => UnitOfMeasure.L,
        "бр" => UnitOfMeasure.Pc,
        Pack => UnitOfMeasure.Pack,
        var other => throw new InvalidOperationException($"Непозната мерна единица: {other}"),
    };
}
