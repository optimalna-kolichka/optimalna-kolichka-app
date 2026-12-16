using Basket.Domain.Models;

namespace Basket.Infrastructure.Geo;

/// <summary>Правилото на FR-06 за избор на най-много max кандидата.</summary>
public static class CandidateSelector
{
    /// <param name="inRadius">Обектите с d ≤ R, които предлагат поне една позиция от списъка.</param>
    /// <param name="mustInclude">Обекти, които влизат винаги (диагностиката подава намерените обекти, т. 4.1.3).</param>
    /// <param name="max">Най-много кандидати (30 по FR-06).</param>
    /// <returns>Кандидатите, подредени по разстояние.</returns>
    public static IReadOnlyList<CandidateStore> Select(
        IReadOnlyCollection<CandidateStore> inRadius,
        IReadOnlyCollection<CandidateStore> mustInclude,
        int max)
    {
        var byDistance = inRadius
            .OrderBy(c => c.DistanceKm)
            .ThenBy(c => c.StoreId)
            .ToList();

        var selected = new List<CandidateStore>(max);
        var taken = new HashSet<int>();

        void Take(CandidateStore c)
        {
            if (selected.Count < max && taken.Add(c.StoreId))
                selected.Add(c);
        }

        foreach (var c in mustInclude.OrderBy(c => c.DistanceKm).ThenBy(c => c.StoreId))
            Take(c);

        // Задължителен обект, който е и в радиуса, се брои веднъж.
        if (selected.Count + byDistance.Count(c => !taken.Contains(c.StoreId)) > max)
        {
            // Първо най-близкият обект на всяка верига (при повече от max вериги, най-близките такива).
            foreach (var nearestOfChain in byDistance.GroupBy(c => c.ChainId).Select(g => g.First())
                         .OrderBy(c => c.DistanceKm).ThenBy(c => c.StoreId))
                Take(nearestOfChain);
        }

        // Останалите места: най-близките от другите обекти.
        foreach (var c in byDistance)
            Take(c);

        return selected
            .OrderBy(c => c.DistanceKm)
            .ThenBy(c => c.StoreId)
            .ToList();
    }
}
