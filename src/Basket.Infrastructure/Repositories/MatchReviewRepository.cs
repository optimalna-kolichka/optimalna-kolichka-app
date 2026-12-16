using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Basket.Infrastructure.Repositories;

public sealed class MatchReviewRepository(AppDbContext db) : IMatchReviewRepository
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
}
