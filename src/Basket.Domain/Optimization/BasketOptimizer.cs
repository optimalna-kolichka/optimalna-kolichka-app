using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Domain.Optimization;

/// <summary>
/// Точна оптимизация (FR-15 до FR-18, т. 5.2.2): всички подмножества K с |K| ≤ k по ред на размера
/// и лексикографски по идентификатор, с поетапна цена и отрязване по долна граница.
/// Не знае откъде идват матриците (т. 4.1.3).
/// </summary>
public sealed class BasketOptimizer : IBasketOptimizer
{
    public const int MaxK = TourPlanner.MaxStores;

    /// <summary>Най-много позиции в списък (FR-11); маската на покритието е 64-битова.</summary>
    public const int MaxItems = 64;

    public BasketOutcome Optimize(
        BasketQuery query,
        PriceMatrix prices,
        DistanceMatrix distances,
        IOptimizationObjective objective)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(distances);
        ArgumentNullException.ThrowIfNull(objective);

        var search = new Search(query, prices, distances, objective);
        return search.Run();
    }

    private sealed class Search
    {
        private readonly BasketQuery _query;
        private readonly PriceMatrix _prices;
        private readonly double[,] _d;
        private readonly IOptimizationObjective _objective;
        private readonly int _n;
        private readonly int _k;

        // Колоните на кандидатите, подредени по идентификатор (S от т. 5.2.2).
        private readonly int[] _byId;

        // Поетапните минимуми: _mins[depth][i] = min_{s ∈ първите depth магазина на K} P[i][s].
        private decimal[][] _mins = [];
        private int[] _chosen = [];

        private decimal _best = decimal.MaxValue;
        private int[]? _bestK;
        private double _bestTour;
        private int[] _bestOrder = [];
        private int? _bestSingle;
        private decimal _bestSingleCost;
        private double _bestSingleTour;

        public Search(BasketQuery query, PriceMatrix prices, DistanceMatrix distances, IOptimizationObjective objective)
        {
            _query = query;
            _prices = prices;
            _d = distances.Km;
            _objective = objective;
            _n = query.Items.Count;
            _k = query.K;

            var cells = prices.Cells;
            var m = prices.StoreIds.Count;

            if (_n == 0)
                throw new ArgumentException("Оптимизация се стартира само при поне една позиция.", nameof(query));
            if (_n > MaxItems)
                throw new ArgumentException($"Най-много {MaxItems} позиции.", nameof(query));
            if (_k is < 1 or > MaxK)
                throw new ArgumentOutOfRangeException(nameof(query), _k, "k трябва да е 1, 2 или 3.");
            if (cells.GetLength(0) != _n || cells.GetLength(1) != m)
                throw new ArgumentException("Размерът на P не съвпада с позициите и кандидатите.", nameof(prices));
            if (_d.GetLength(0) != m + 1 || _d.GetLength(1) != m + 1)
                throw new ArgumentException("Матрицата d трябва да е (кандидати + 1) × (кандидати + 1).", nameof(distances));
            if (prices.StoreIds.Distinct().Count() != m)
                throw new ArgumentException("Кандидатите се повтарят.", nameof(prices));

            _byId = Enumerable.Range(0, m).OrderBy(s => prices.StoreIds[s]).ToArray();
        }

        public BasketOutcome Run()
        {
            var cells = _prices.Cells;

            // 1. Позиция, която липсва във всички кандидати.
            for (var i = 0; i < _n; i++)
            {
                var offered = false;
                foreach (var s in _byId)
                {
                    if (cells[i, s] is not null)
                    {
                        offered = true;
                        break;
                    }
                }
                if (!offered)
                    return new BasketFailure(BasketFailureCode.ProductUnavailable);
            }

            // 2. S' = магазините, които стратегията допуска.
            var allowed = _byId.Where(s => _objective.IsStoreAllowed(_d[0, s + 1])).ToArray();

            // 3–4. Всички K ⊆ S' по ред на размера, вътре лексикографски.
            _mins = new decimal[_k + 1][];
            for (var depth = 0; depth <= _k; depth++)
                _mins[depth] = new decimal[_n];
            Array.Fill(_mins[0], decimal.MaxValue);

            for (var size = 1; size <= _k && size <= allowed.Length; size++)
            {
                _chosen = new int[size];
                Enumerate(allowed, size, depth: 0, from: 0);
            }

            // 5. Няма допустимо K.
            if (_bestK is null)
            {
                return new BasketFailure(CoverableWithin(_byId, _k)
                    ? BasketFailureCode.TourLimitExceeded
                    : BasketFailureCode.StoreLimitExceeded);
            }

            // 6–7. Резултатът.
            return BuildResult();
        }

        private void Enumerate(int[] allowed, int size, int depth, int from)
        {
            var cells = _prices.Cells;
            var prev = _mins[depth];
            var next = _mins[depth + 1];

            for (var j = from; j <= allowed.Length - (size - depth); j++)
            {
                var s = allowed[j];
                for (var i = 0; i < _n; i++)
                {
                    var cell = cells[i, s];
                    next[i] = cell is not null && cell.Cost < prev[i] ? cell.Cost : prev[i];
                }
                _chosen[depth] = s;

                if (depth + 1 < size)
                    Enumerate(allowed, size, depth + 1, j + 1);
                else
                    Evaluate(next, size);
            }
        }

        private void Evaluate(decimal[] mins, int size)
        {
            var sum = 0m;
            for (var i = 0; i < _n; i++)
            {
                if (mins[i] == decimal.MaxValue)
                    return;                                  // K не покрива списъка
                sum += mins[i];
            }

            var price = Money.Round(sum);
            if (price > _best)
                return;                                      // долна граница: Cost(K) ≥ price

            var (tour, order) = TourPlanner.Shortest(_chosen, _d);
            if (!_objective.IsTourAllowed(tour))
                return;

            var cost = _objective.Cost(price, tour);

            // Най-добрият единичен магазин по същите правила (FR-18): по-ниско C, после по-къса обиколка.
            if (size == 1 && (_bestSingle is null || cost < _bestSingleCost
                    || (cost == _bestSingleCost && Math.Round(tour, 3) < Math.Round(_bestSingleTour, 3))))
            {
                _bestSingle = _chosen[0];
                _bestSingleCost = cost;
                _bestSingleTour = tour;
            }

            // FR-18: по-малко магазини (редът на обхождане), по-къса обиколка с точност 1 м, първото по ред.
            if (cost < _best
                || (cost == _best && size == _bestK!.Length && Math.Round(tour, 3) < Math.Round(_bestTour, 3)))
            {
                _best = cost;
                _bestK = (int[])_chosen.Clone();
                _bestTour = tour;
                _bestOrder = order;
            }
        }

        /// <summary>Покрива ли се списъкът от някое K ⊆ stores с |K| ≤ k, без значение от разстоянията.</summary>
        private bool CoverableWithin(int[] stores, int k)
        {
            var full = _n == 64 ? ulong.MaxValue : (1UL << _n) - 1;
            var masks = stores.Select(s => CoverMask(s)).Where(mask => mask != 0).Distinct().ToArray();
            return Covers(masks, k, 0, 0UL, full);
        }

        private static bool Covers(ulong[] masks, int left, int from, ulong acc, ulong full)
        {
            if (acc == full)
                return true;
            if (left == 0)
                return false;
            for (var j = from; j < masks.Length; j++)
            {
                if (Covers(masks, left - 1, j + 1, acc | masks[j], full))
                    return true;
            }
            return false;
        }

        private ulong CoverMask(int s)
        {
            var mask = 0UL;
            for (var i = 0; i < _n; i++)
            {
                if (_prices.Cells[i, s] is not null)
                    mask |= 1UL << i;
            }
            return mask;
        }

        private BasketResult BuildResult()
        {
            var cells = _prices.Cells;
            var ids = _prices.StoreIds;
            var lines = new List<BasketLine>(_n);
            var price = 0m;

            for (var i = 0; i < _n; i++)
            {
                // Най-евтиният магазин в K; при равна сума остава първият по идентификатор.
                PriceCell? bestCell = null;
                var bestStore = -1;
                foreach (var s in _bestK!)
                {
                    var cell = cells[i, s];
                    if (cell is not null && (bestCell is null || cell.Cost < bestCell.Cost))
                    {
                        bestCell = cell;
                        bestStore = s;
                    }
                }

                price += bestCell!.Cost;
                lines.Add(new BasketLine(
                    i,
                    ids[bestStore],
                    bestCell.ChainProductId,
                    bestCell.PackPrice,
                    bestCell.UnitPrice,
                    bestCell.Packs,
                    bestCell.Cost,
                    bestCell.PromoClass));
            }

            var basketPrice = Money.Round(price);
            var fuel = _best - basketPrice;
            int? singleId = _bestSingle is { } single ? ids[single] : null;

            return new BasketResult(
                _bestOrder.Select(s => ids[s]).ToArray(),
                lines,
                basketPrice,
                _bestTour,
                fuel,
                _best,
                singleId,
                singleId is null ? null : _bestSingleCost,
                singleId is null ? null : _bestSingleCost - _best,
                _prices.PricesDate);
        }
    }
}
