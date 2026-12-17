namespace Basket.Domain.Optimization;

/// <summary>
/// Точната обиколка D(K) (FR-15): най-краткият затворен път изходна точка → всички магазини от K → изходна точка.
/// При |K| ≤ 3 се пробват всички |K|! ≤ 6 подредби (т. 5.2.2).
/// </summary>
public static class TourPlanner
{
    /// <summary>Най-големият брой магазини, за който пълното пробване е разумно.</summary>
    public const int MaxStores = 3;

    /// <summary>
    /// Колоните в stores са индекси на кандидатите (от 0); в d индексът на кандидат s е s + 1, а 0 е изходната точка.
    /// При равни дължини остава първата подредба (в реда на stores).
    /// </summary>
    public static (double Km, int[] Order) Shortest(IReadOnlyList<int> stores, double[,] d)
    {
        if (stores.Count == 0)
            return (0, []);
        if (stores.Count > MaxStores)
            throw new ArgumentOutOfRangeException(nameof(stores), "Обиколката се търси за най-много 3 магазина.");

        var current = stores.ToArray();
        var best = (Km: double.PositiveInfinity, Order: current);
        Permute(current, 0, d, ref best);
        return best;
    }

    private static void Permute(int[] a, int start, double[,] d, ref (double Km, int[] Order) best)
    {
        if (start == a.Length)
        {
            var km = Length(a, d);
            if (km < best.Km)
                best = (km, (int[])a.Clone());
            return;
        }

        // Лексикографски ред на подредбите: на позиция start слагаме поред всеки от оставащите.
        for (var i = start; i < a.Length; i++)
        {
            var rotated = (int[])a.Clone();
            var picked = rotated[i];
            Array.Copy(rotated, start, rotated, start + 1, i - start);
            rotated[start] = picked;
            Permute(rotated, start + 1, d, ref best);
        }
    }

    private static double Length(int[] order, double[,] d)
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
}
