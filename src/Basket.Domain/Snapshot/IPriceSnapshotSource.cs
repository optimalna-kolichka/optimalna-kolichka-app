namespace Basket.Domain.Snapshot;

/// <summary>Откъде PriceSnapshotCache зарежда нова снимка (в системата: IPriceRepository, т. 4.1.2).</summary>
public interface IPriceSnapshotSource
{
    Task<PriceSnapshot> LoadAsync(CancellationToken ct);
}
