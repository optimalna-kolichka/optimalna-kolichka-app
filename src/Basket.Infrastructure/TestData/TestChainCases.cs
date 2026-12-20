using Basket.Domain.Models;

namespace Basket.Infrastructure.TestData;

/// <summary>
/// The labelled test set (specification 4.2, architecture 5.1): one product per promotion case, so that scenario
/// СЦ-4 and the boundary cases of КП-2 can be shown and checked in the running application.
/// Each case gives the price for every day before the last day E (offset 0 is E); null means "not offered",
/// which is a day without observation (FR-23).
/// </summary>
public static class TestChainCases
{
    /// <summary>Days of history before E (E−44 … E).</summary>
    public const int HistoryDays = 44;

    /// <summary>One test product: its name, the class it must get on E, and its price on each day.</summary>
    public sealed record Case(string Name, PromoClass? Expected, Func<int, (decimal Retail, decimal? Promo)?> PriceOn);

    private static (decimal, decimal?)? Regular(decimal price) => (price, null);
    private static (decimal, decimal?)? Promo(decimal retail, decimal promo) => (retail, promo);

    public static readonly IReadOnlyList<Case> All =
    [
        // СЦ-4: 30 days at 2,00 €, 7 days at 2,60 €, now 2,08 € with the label "−20%" → P30 = 2,00, δ = −4%, inflated.
        new("ТЕСТ Кафе мляно 250 г (СЦ-4, надута)", PromoClass.Inflated, k => k switch
        {
            > 37 => null,
            >= 8 => Regular(2.00m),
            >= 1 => Regular(2.60m),
            _ => Promo(2.60m, 2.08m),
        }),
        new("ТЕСТ Чай билков 20 бр (реална, δ = 10%)", PromoClass.Real,
            k => k == 0 ? Promo(2.00m, 1.80m) : Regular(2.00m)),
        new("ТЕСТ Бисквити 200 г (граница δ = 5%, реална)", PromoClass.Real,
            k => k == 0 ? Promo(2.00m, 1.90m) : Regular(2.00m)),
        new("ТЕСТ Ориз 1 кг (граница δ = 0, фиктивна)", PromoClass.Fictitious,
            k => k == 0 ? Promo(2.10m, 2.00m) : Regular(2.00m)),
        new("ТЕСТ Паста 500 г (слабо намаление, δ = 2,5%)", PromoClass.WeakDiscount,
            k => k == 0 ? Promo(2.00m, 1.95m) : Regular(2.00m)),
        // One day at exactly 110% of P30 inside [t₀−38, t₀−1] makes H true.
        new("ТЕСТ Олио 1 л (граница: повишение точно 10%, надута)", PromoClass.Inflated, k => k switch
        {
            0 => Promo(2.00m, 1.95m),
            35 => Regular(2.20m),
            _ => Regular(2.00m),
        }),
        new("ТЕСТ Захар 1 кг (2 дни без наблюдение, реална)", PromoClass.Real, k => k switch
        {
            0 => Promo(2.00m, 1.80m),
            10 or 11 => null,
            _ => Regular(2.00m),
        }),
        new("ТЕСТ Брашно 1 кг (3 дни без наблюдение, недостатъчно данни)", PromoClass.InsufficientData, k => k switch
        {
            0 => Promo(2.00m, 1.80m),
            10 or 11 or 12 => null,
            _ => Regular(2.00m),
        }),
        new("ТЕСТ Сирене 400 г (промоция в петия си ден, реална)", PromoClass.Real,
            k => k <= 4 ? Promo(2.00m, 1.80m) : Regular(2.00m)),
        // No promotion: the history shows an unusual jump on E−10 (FR-24).
        new("ТЕСТ Масло 125 г (необичаен скок в историята)", null,
            k => k == 10 ? Regular(3.00m) : Regular(2.00m)),
    ];

    /// <summary>The price intervals of a case ending on <paramref name="end"/>: equal consecutive days form one interval.</summary>
    public static IReadOnlyList<PriceIntervalRow> Intervals(Case testCase, DateOnly end)
    {
        var result = new List<PriceIntervalRow>();
        for (var k = HistoryDays; k >= 0; k--)
        {
            var day = end.AddDays(-k);
            if (testCase.PriceOn(k) is not { } price)
                continue;
            var last = result.Count > 0 ? result[^1] : null;
            if (last is not null && last.ToDay == day.AddDays(-1) && last.Retail == price.Retail && last.Promo == price.Promo)
                result[^1] = last with { ToDay = day };
            else
                result.Add(new PriceIntervalRow(day, day, price.Retail, price.Promo));
        }
        // The interval that reaches E stays open, as for current prices.
        if (result.Count > 0 && result[^1].ToDay == end)
            result[^1] = result[^1] with { ToDay = null };
        return result;
    }
}
