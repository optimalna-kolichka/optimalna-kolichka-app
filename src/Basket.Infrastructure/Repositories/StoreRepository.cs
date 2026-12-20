using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Basket.Infrastructure.Data;
using Basket.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Basket.Infrastructure.Repositories;

/// <summary>Stores и GeocodeCache през EF Core (т. 4.2.1).</summary>
public sealed class StoreRepository(AppDbContext db) : IStoreRepository
{
    public async Task<IReadOnlyList<int>> GetPendingStoreIdsAsync(CancellationToken ct)
        => await db.Stores.AsNoTracking()
            .Where(s => s.GeoStatus == GeoStatus.Pending)
            .OrderBy(s => s.Id)
            .Select(s => s.Id)
            .ToListAsync(ct);

    public Task<StoreGeoTask?> GetGeoTaskAsync(int storeId, CancellationToken ct)
        => (from s in db.Stores.AsNoTracking()
            join c in db.Chains.AsNoTracking() on s.ChainId equals c.Id
            where s.Id == storeId
            select new StoreGeoTask(
                s.Id, c.Name, s.KzpObjectName, s.Ekatte,
                db.Stores.Count(o => o.ChainId == s.ChainId && o.Ekatte == s.Ekatte)))
            .FirstOrDefaultAsync(ct);

    public async Task SetGeoResultAsync(int storeId, GeoStatus status, GeoPoint? location, CancellationToken ct)
        => await db.Stores
            .Where(s => s.Id == storeId)
            .ExecuteUpdateAsync(u => u
                .SetProperty(s => s.GeoStatus, status)
                .SetProperty(s => s.Lat, location == null ? null : location.Lat)
                .SetProperty(s => s.Lon, location == null ? null : location.Lon), ct);

    public async Task<IReadOnlyList<StoreAdminRow>> ListStoresAsync(GeoStatus? status, CancellationToken ct)
        => await (
            from s in db.Stores.AsNoTracking()
            join c in db.Chains.AsNoTracking() on s.ChainId equals c.Id
            where status == null || s.GeoStatus == status
            orderby c.Name, s.Ekatte, s.KzpObjectName
            select new StoreAdminRow(s.Id, c.Name, s.KzpObjectName, s.Ekatte, s.GeoStatus, s.Lat, s.Lon)
        ).ToListAsync(ct);

    public async Task<CachedAddress?> GetCachedAddressAsync(string query, DateTimeOffset notBefore, CancellationToken ct)
    {
        var row = await db.GeocodeCache.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Query == query && x.CreatedAt >= notBefore, ct);

        if (row is null)
            return null;

        var location = row.Lat is { } lat && row.Lon is { } lon ? new GeoPoint(lat, lon) : null;
        return new CachedAddress(row.Query, location, row.CreatedAt);
    }

    public async Task CacheAddressAsync(string query, GeoPoint? location, DateTimeOffset createdAt, CancellationToken ct)
    {
        var row = await db.GeocodeCache.FirstOrDefaultAsync(x => x.Query == query, ct);
        if (row is null)
        {
            row = new GeocodeCacheEntity { Query = query };
            db.GeocodeCache.Add(row);
        }

        row.Lat = location?.Lat;
        row.Lon = location?.Lon;
        row.CreatedAt = createdAt;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Две заявки за един и същ адрес едновременно: другата вече го е записала.
            db.ChangeTracker.Clear();
        }
    }

    public Task<int> DeleteCachedAddressesAsync(DateTimeOffset before, CancellationToken ct)
        => db.GeocodeCache.Where(x => x.CreatedAt < before).ExecuteDeleteAsync(ct);
}
