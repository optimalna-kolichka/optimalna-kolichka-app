using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

/// <summary>Геокодиране и кандидат-магазини (FR-05, FR-06, т. 4.1.2).</summary>
public interface IStoreLocator
{
    Task<GeoPoint?> ResolveAddressAsync(string query, CancellationToken ct);

    CandidateSet FindCandidates(
        GeoPoint origin,
        double radiusKm,
        IReadOnlySet<int>? allowedStores = null,
        IReadOnlyCollection<int>? mustInclude = null,
        int max = 30);   // обекти + матрица d

    Task<int> GeocodePendingStoresAsync(CancellationToken ct);
}
