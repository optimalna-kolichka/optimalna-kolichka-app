using Basket.Domain.Interfaces;
using Basket.Domain.Models;

namespace Basket.Tests.Optimization;

/// <summary>
/// Еталонът от т. 5.2.2 (КП-1): същата задача по определението от FR-15 до FR-18,
/// но с пълно изброяване, без отрязване и без предварително махане на магазини.
/// Написан е отделно от оптимизатора, за да не повтаря неговите грешки.
/// </summary>
public static class BruteForceReference
{
    public sealed record Answer(
        BasketFailureCode? Failure,
        int[] StoreIds,
        decimal BasketPrice,
        double TourKm,
        decimal TotalCost,
        int? BestSingleId,
        decimal? BestSingleCost);

    public static Answer Solve(BasketQuery query, PriceMatrix prices, DistanceMatrix distances, IOptimizationObjective objective)
    {
        var n = query.Items.Count;
        var m = prices.StoreIds.Count;
        var cells = prices.Cells;

        for (var i = 0; i < n; i++)
        {
            if (Enumerable.Range(0, m).All(s => cells[i, s] is null))
                return new Answer(BasketFailureCode.ProductUnavailable, [], 0, 0, 0, null, null);
        }

        var feasible = new List<(int[] Ids, decimal Price, double Tour, decimal Cost)>();
        var anyCover = false;

        for (var mask = 1; mask < 1 << m; mask++)
        {
            var subset = Enumerable.Range(0, m).Where(s => (mask & (1 << s)) != 0).ToArray();
            if (subset.Length > query.K)
                continue;

            decimal? sum = 0m;
            for (var i = 0; i < n && sum is not null; i++)
            {
                var costs = subset.Select(s => cells[i, s]?.Cost).Where(c => c is not null).ToList();
                sum = costs.Count == 0 ? null : sum + costs.Min();
            }
            if (sum is null)
                continue;
            anyCover = true;

            var price = Math.Round(sum.Value, 2, MidpointRounding.AwayFromZero);
            var tour = Permutations(subset).Min(p => Length(p, distances.Km));
            if (!objective.IsTourAllowed(tour))
                continue;

            var ids = subset.Select(s => prices.StoreIds[s]).OrderBy(id => id).ToArray();
            feasible.Add((ids, price, tour, objective.Cost(price, tour)));
        }

        if (feasible.Count == 0)
        {
            return new Answer(
                anyCover ? BasketFailureCode.TourLimitExceeded : BasketFailureCode.StoreLimitExceeded,
                [], 0, 0, 0, null, null);
        }

        // FR-18: C, после брой магазини, после обиколката с точност 1 м, после идентификаторите.
        var ranked = feasible
            .OrderBy(f => f.Cost)
            .ThenBy(f => f.Ids.Length)
            .ThenBy(f => Math.Round(f.Tour, 3))
            .ThenBy(f => f.Ids, IdListComparer.Instance)
            .ToList();
        var best = ranked[0];
        var single = ranked.FirstOrDefault(f => f.Ids.Length == 1);

        return new Answer(null, best.Ids, best.Price, best.Tour, best.Cost,
            single.Ids?[0], single.Ids is null ? null : single.Cost);
    }

    private static double Length(IReadOnlyList<int> order, double[,] d)
    {
        var km = 0.0;
        var from = 0;
        foreach (var s in order)
        {
            km += d[from, s + 1];
            from = s + 1;
        }
        return km + d[from, 0];
    }

    private static IEnumerable<int[]> Permutations(int[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }
        for (var i = 0; i < items.Length; i++)
        {
            var rest = items.Where((_, j) => j != i).ToArray();
            foreach (var tail in Permutations(rest))
                yield return [items[i], .. tail];
        }
    }

    private sealed class IdListComparer : IComparer<int[]>
    {
        public static readonly IdListComparer Instance = new();

        public int Compare(int[]? x, int[]? y)
        {
            for (var i = 0; i < Math.Min(x!.Length, y!.Length); i++)
            {
                var c = x[i].CompareTo(y[i]);
                if (c != 0)
                    return c;
            }
            return x.Length.CompareTo(y.Length);
        }
    }
}
