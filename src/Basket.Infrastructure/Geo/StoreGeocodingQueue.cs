using System.Threading.Channels;

namespace Basket.Infrastructure.Geo;

/// <summary>
/// Фоновата опашка от обекти за геокодиране (т. 4.1.2). Обект, който остава „чака“ (например при 429 от Overpass),
/// се отлага до следващия внос, вместо да се пробва пак на всеки 10 минути.
/// </summary>
public sealed class StoreGeocodingQueue
{
    private readonly Channel<int> _channel = Channel.CreateUnbounded<int>();
    private readonly HashSet<int> _queued = [];
    private readonly HashSet<int> _deferred = [];
    private readonly Lock _lock = new();

    public int Count
    {
        get { lock (_lock) return _queued.Count; }
    }

    /// <summary>Добавя обекта, ако още не е в опашката и (без includeDeferred) не е отложен.</summary>
    public bool Enqueue(int storeId, bool includeDeferred)
    {
        lock (_lock)
        {
            if (!includeDeferred && _deferred.Contains(storeId))
                return false;
            if (!_queued.Add(storeId))
                return false;

            _deferred.Remove(storeId);
        }

        _channel.Writer.TryWrite(storeId);
        return true;
    }

    /// <summary>Следващият обект или null, ако за <paramref name="timeout"/> не дойде нищо.</summary>
    public async Task<int?> ReadAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            return await _channel.Reader.ReadAsync(cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Обектът е обработен; deferred = остава „чака“ до следващия внос.</summary>
    public void Complete(int storeId, bool deferred)
    {
        lock (_lock)
        {
            _queued.Remove(storeId);
            if (deferred)
                _deferred.Add(storeId);
        }
    }
}
