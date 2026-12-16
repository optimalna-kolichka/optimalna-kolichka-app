using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

public sealed class MatchReviewRepository(AppDbContext db, IShoppingListRepository lists) : IMatchReviewRepository
{
    public async Task<IReadOnlyList<MatchReview>> GetAllAsync(CancellationToken ct)
        => await db.MatchReviews
            .Select(r => new MatchReview(r.ProductAId, r.ProductBId, r.Sim, r.Status))
            .ToListAsync(ct);

    public async Task AddAsync(IReadOnlyList<MatchReview> reviews, CancellationToken ct)
    {
        db.MatchReviews.AddRange(reviews.Select(r => new MatchReviewEntity
        {
            ProductAId = r.ProductAId,
            ProductBId = r.ProductBId,
            Sim = r.Sim,
            Status = r.Status,
        }));
        await db.SaveChangesAsync(ct);
    }

    public Task<MatchReview?> FindAsync(int id, CancellationToken ct)
        => db.MatchReviews.Where(r => r.Id == id)
            .Select(r => new MatchReview(r.ProductAId, r.ProductBId, r.Sim, r.Status))
            .SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<MatchReviewItem>> GetQueueAsync(
        MatchReviewStatus? status, int limit, CancellationToken ct)
    {
        var rows = await (
            from r in db.MatchReviews.Where(r => status == null || r.Status == status)
                .OrderByDescending(r => r.Sim).ThenBy(r => r.Id).Take(limit)
            join a in db.ChainProducts on r.ProductAId equals a.Id
            join b in db.ChainProducts on r.ProductBId equals b.Id
            join chainA in db.Chains on a.ChainId equals chainA.Id
            join chainB in db.Chains on b.ChainId equals chainB.Id
            orderby r.Sim descending, r.Id
            select new { r, a, b, ChainA = chainA.Name, ChainB = chainB.Name }).AsNoTracking().ToListAsync(ct);

        return rows.ConvertAll(x => new MatchReviewItem(
            x.r.Id, x.r.Sim, x.r.Status.ToString(), ToProduct(x.a, x.ChainA), ToProduct(x.b, x.ChainB)));
    }

    public Task<bool> HasRejectedPairAsync(IReadOnlyCollection<int> productIds, CancellationToken ct)
        => db.MatchReviews.AnyAsync(r => r.Status == MatchReviewStatus.Rejected
            && productIds.Contains(r.ProductAId) && productIds.Contains(r.ProductBId), ct);

    public async Task<bool> DecideAsync(
        int id, MatchReviewStatus status, string adminId, (int Keep, int Remove)? merge, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // shortcut: пази само от двойно решение за една двойка; при повече администратори трябва заключване на общите продукти.
        var decided = await db.MatchReviews
            .Where(r => r.Id == id && r.Status == MatchReviewStatus.Pending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(r => r.Status, status)
                .SetProperty(r => r.DecidedBy, adminId)
                .SetProperty(r => r.DecidedAt, DateTimeOffset.UtcNow), ct);
        if (decided == 0)
            return false;

        if (merge is var (keep, remove))
        {
            await lists.RedirectCanonicalAsync(remove, keep, ct);
            await db.ChainProducts.Where(p => p.CanonicalId == remove)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.CanonicalId, keep), ct);
            var removed = db.CanonicalProducts.Where(c => c.Id == remove);
            await db.CanonicalProducts.Where(c => c.Id == keep && c.Unit == "оп")
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.Unit, removed.Select(x => x.Unit).Single()), ct);
            await removed.ExecuteDeleteAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return true;
    }

    private static MatchReviewProduct ToProduct(ChainProductEntity p, string chain)
        => new(p.Id, p.Name, chain[..chain.LastIndexOf('_')], p.Qty, p.Unit?.TrimEnd());
}
