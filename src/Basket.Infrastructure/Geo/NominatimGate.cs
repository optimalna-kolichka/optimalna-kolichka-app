using System.Diagnostics;
using Basket.Domain.Models;

namespace Basket.Infrastructure.Geo;

/// <summary>
/// Една заявка към Nominatim наведнъж и поне 1 s между края на една и началото на следващата (правилата на OSM, т. 4.3).
/// Двете опашки минават през една врата: фоновата заявка чака, докато има чакаща приоритетна.
/// </summary>
public sealed class NominatimGate(TimeSpan interval)
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private int _priorityWaiting;
    private long _lastEnd;
    private bool _used;

    public NominatimGate() : this(TimeSpan.FromSeconds(1)) { }

    /// <summary>
    /// Връща, когато е редът на заявката и е минал интервалът от края на предишната.
    /// Редът се пази, докато върнатият обект не се освободи (след отговора).
    /// </summary>
    public async Task<IDisposable> EnterAsync(GeocodeQueue queue, CancellationToken ct)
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
            if (_used)
            {
                var wait = interval - Stopwatch.GetElapsedTime(_lastEnd);
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, ct);
            }
        }
        catch
        {
            _turn.Release();
            throw;
        }

        return new Turn(this);
    }

    private void Leave()
    {
        _lastEnd = Stopwatch.GetTimestamp();
        _used = true;
        _turn.Release();
    }

    private sealed class Turn(NominatimGate gate) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
                gate.Leave();
        }
    }
}
