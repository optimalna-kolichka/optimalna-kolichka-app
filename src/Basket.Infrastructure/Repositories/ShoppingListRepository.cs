using Basket.Domain.Interfaces;
using Basket.Domain.Lists;
using Basket.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

public sealed class ShoppingListRepository(AppDbContext db) : IShoppingListRepository
{
    public async Task RedirectCanonicalAsync(int fromId, int toId, CancellationToken ct)
    {
        // Списък само с конкретни продукти не се променя: два продукта от един общ са позволени (FR-11).
        var lists = await db.ShoppingLists.Include(l => l.Items)
            .Where(l => l.Items.Any(i => i.CanonicalId == fromId || i.CanonicalId == toId))
            .ToListAsync(ct);
        var packQty = await db.ChainProducts
            .Where(p => p.CanonicalId == fromId || p.CanonicalId == toId)
            .ToDictionaryAsync(p => p.Id, p => p.Qty, ct);

        foreach (var list in lists)
        {
            var equivalents = list.Items.Where(i => i.CanonicalId == fromId || i.CanonicalId == toId).ToList();
            var products = list.Items.Where(i => i.ChainProductId is { } id && packQty.ContainsKey(id)).ToList();
            if (products.Count == 0 && equivalents.TrueForAll(i => i.CanonicalId == toId))
                continue;

            var kept = equivalents.Find(i => i.CanonicalId == toId) ?? equivalents[0];
            // Опаковки без разпознато количество не могат да се превърнат в кг, л или бр и отпадат.
            // Сборът може да надхвърли numeric(8,3) и да провали цялото съпоставяне, затова се спира на границата.
            kept.Qty = Math.Min(ShoppingListService.MaxQuantity,
                equivalents.Sum(i => i.Qty) + products.Sum(i => i.Qty * (packQty[i.ChainProductId!.Value] ?? 0)));
            kept.CanonicalId = toId;
            foreach (var item in equivalents.Concat(products).Where(i => i != kept))
                list.Items.Remove(item);
            list.UpdatedAt = DateTimeOffset.UtcNow; // сменя версията (т. 4.1.5)
        }
        await db.SaveChangesAsync(ct);
    }
}
