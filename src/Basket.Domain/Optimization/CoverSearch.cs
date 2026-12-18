using Basket.Domain.Models;

namespace Basket.Domain.Optimization;

/// <summary>
/// Изброяванията за диагностиката (т. 5.2.2): покритие на списъка без цени, само по това кой магазин
/// какво предлага, и без лимита на обиколката.
/// </summary>
public static class CoverSearch
{
    /// <summary>
    /// MinTourCovering(S, k): най-късата обиколка D(K) сред K ⊆ S с |K| ≤ k, които покриват списъка;
    /// null, ако такова K няма.
    /// </summary>
    public static double? MinTourCovering(PriceMatrix prices, DistanceMatrix distances, int k)
    {
        var masks = Masks(prices);
        var full = Full(prices.Cells.GetLength(0));
        double? best = null;

        foreach (var subset in Subsets(masks.Length, Math.Min(k, TourPlanner.MaxStores)))
        {
            var acc = 0UL;
            foreach (var s in subset)
                acc |= masks[s];
            if (acc != full)
                continue;

            var (km, _) = TourPlanner.Shortest(subset, distances.Km);
            if (best is null || km < best)
                best = km;
        }
        return best;
    }

    /// <summary>Най-малкият брой магазини (до maxStores), с който списъкът се покрива; null, ако трябват повече.</summary>
    public static int? MinStoresCovering(PriceMatrix prices, int maxStores = 3)
    {
        var masks = Masks(prices).Where(m => m != 0).Distinct().ToArray();
        var full = Full(prices.Cells.GetLength(0));

        for (var size = 1; size <= maxStores; size++)
        {
            foreach (var subset in Subsets(masks.Length, size, exactly: true))
            {
                var acc = 0UL;
                foreach (var s in subset)
                    acc |= masks[s];
                if (acc == full)
                    return size;
            }
        }
        return null;
    }

    /// <summary>
    /// Закръгляне нагоре до 0,5 км (FR-20). Без предварително закръгляне: проверките (d ≤ R, D ≤ D_max)
    /// са с точната стойност, затова и предложеният минимум трябва да е поне толкова.
    /// </summary>
    public static double CeilToHalfKm(double km) => Math.Ceiling(km * 2) / 2;

    private static ulong[] Masks(PriceMatrix prices)
    {
        var cells = prices.Cells;
        var n = cells.GetLength(0);
        if (n > 64)
            throw new ArgumentException("Най-много 64 позиции.", nameof(prices));

        var masks = new ulong[cells.GetLength(1)];
        for (var s = 0; s < masks.Length; s++)
            for (var i = 0; i < n; i++)
                if (cells[i, s] is not null)
                    masks[s] |= 1UL << i;
        return masks;
    }

    private static ulong Full(int n) => n == 64 ? ulong.MaxValue : (1UL << n) - 1;

    private static IEnumerable<int[]> Subsets(int m, int maxSize, bool exactly = false)
    {
        for (var size = exactly ? maxSize : 1; size <= maxSize; size++)
        {
            var idx = Enumerable.Range(0, size).ToArray();
            if (size > m)
                yield break;
            while (true)
            {
                yield return (int[])idx.Clone();
                var j = size - 1;
                while (j >= 0 && idx[j] == m - size + j)
                    j--;
                if (j < 0)
                    break;
                idx[j]++;
                for (var t = j + 1; t < size; t++)
                    idx[t] = idx[t - 1] + 1;
            }
        }
    }
}
