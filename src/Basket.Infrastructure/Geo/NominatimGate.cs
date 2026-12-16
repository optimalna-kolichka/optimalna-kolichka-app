using System.Diagnostics;
using Basket.Domain.Models;

namespace Basket.Infrastructure.Geo;

/// <summary>
/// Общият интервал между заявките към Nominatim (1 s по правилата на OSM, т. 4.3).
/// Двете опашки минават през една врата: фоновата заявка чака, докато има чакаща приоритетна.
/// </summary>
public sealed class NominatimGate(TimeSpan interval)
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private int _priorityWaiting;
    private long _lastStart;
    private bool _started;

    public NominatimGate() : this(TimeSpan.FromSeconds(1)) { }

    /// <summary>Връща, когато е редът на заявката и е минал интервалът от предишната.</summary>
    public async Task WaitAsync(GeocodeQueue queue, CancellationToken ct)
    {
        var priority = queue == GeocodeQueue.Priority;
        if (priority)
            Interlocked.Increment(ref _priorityWaiting);

        try
        {
            while (true)
            {
                await _turn.WaitAsync(ct);
                if (priority || Volatile.Read(ref _priorityWaiting) == 0)
                    break;

                // Пропуска реда си на приоритетната заявка и опитва отново.
                _turn.Release();
                await Task.Delay(20, ct);
            }
        }
        finally
        {
            if (priority)
                Interlocked.Decrement(ref _priorityWaiting);
        }

        try
        {
            if (_started)
            {
                var wait = interval - Stopwatch.GetElapsedTime(_lastStart);
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, ct);
            }

            _lastStart = Stopwatch.GetTimestamp();
            _started = true;
        }
        finally
        {
            _turn.Release();
        }
    }
}
