using Basket.Domain.Matching;
using Basket.Domain.Models;

namespace Basket.Tests.Matching;

/// <summary>Съпоставяне на новите продукти (FR-09, FR-10, т. 5.2.3).</summary>
public class MatchPlannerTests
{
    private const string GtinA = "3800000000010";
    private const string GtinB = "3800000000027";

    private static ChainProduct New(int id, string name, string code = "1", short category = 1)
        => new(id, id, code, name, category, null, null, null, null, null);

    private static ChainProduct Matched(int id, int canonicalId, string name, decimal? litres = null, string? gtin = null)
        => new(id, id, gtin ?? "1", name, 1, gtin, null, litres, litres is null ? null : UnitOfMeasure.L, canonicalId);

    private static MatchPlan Plan(ChainProduct[] products, params MatchReview[] reviews)
        => MatchPlanner.Plan(products, reviews, new BrandDictionary([]), new Dictionary<int, short>());

    private static int[] MemberIds(MatchedGroup group) => group.NewMembers.Select(p => p.Id).ToArray();

    [Fact]
    public void New_products_from_the_same_day_are_matched_to_each_other()
    {
        var plan = Plan([New(1, "Мляко Верея 1 л"), New(2, "МЛЯКО ВЕРЕЯ 1л")]);

        var group = Assert.Single(plan.Groups);
        Assert.Null(group.CanonicalId);
        Assert.Equal([1, 2], MemberIds(group));
        Assert.Equal(new MatchRunSummary(NewProducts: 2, Merged: 1, ToReview: 0, Distinct: 1), plan.Summary);
    }

    [Fact]
    public void Product_without_match_gets_its_own_group()
    {
        var plan = Plan([New(1, "Мляко Верея 1 л"), New(2, "Нектар праскова 1 л")]);

        Assert.Equal([[1], [2]], plan.Groups.Select(MemberIds));
        Assert.Equal("Нектар праскова 1 л", plan.Groups[1].DisplayName);
        Assert.Equal(UnitOfMeasure.L, plan.Groups[1].Unit);
    }

    [Fact]
    public void New_product_gets_quantity_brand_and_barcode()
    {
        var plan = MatchPlanner.Plan([New(1, "Мляко Верея 500 мл", GtinA)], [], new BrandDictionary(["Верея"]), new Dictionary<int, short>());

        var product = Assert.Single(plan.Groups[0].NewMembers);
        Assert.Equal((GtinA, "верея", 0.5m, UnitOfMeasure.L), (product.Gtin, product.Brand, product.Qty, product.Unit));
    }

    [Fact]
    public void New_product_joins_existing_group()
    {
        var plan = Plan([Matched(1, 70, "Мляко Верея 1 л", 1), New(2, "Мляко Верея 1 л")]);

        var group = Assert.Single(plan.Groups);
        Assert.Equal(70, group.CanonicalId);
        Assert.Equal([2], MemberIds(group));
    }

    [Fact]
    public void Other_category_is_not_a_candidate()
        => Assert.Equal(2, Plan([New(1, "Мляко 1 л"), New(2, "Мляко 1 л", category: 2)]).Groups.Count);

    [Fact]
    public void Same_barcode_joins_across_categories_and_keeps_the_first_category()
    {
        var plan = Plan([New(1, "Мляко", GtinA, category: 5), New(2, "Прясно краве 1 л", GtinA, category: 6)]);

        var group = Assert.Single(plan.Groups);
        Assert.Equal(5, group.Category);
        Assert.Equal("Мляко", group.DisplayName);
    }

    [Fact]
    public void Group_unit_comes_from_the_first_member_with_known_quantity()
    {
        Assert.Equal(UnitOfMeasure.Pack, Plan([New(1, "Мляко", GtinA)]).Groups[0].Unit);
        Assert.Equal(UnitOfMeasure.L, Plan([New(1, "Мляко", GtinA), New(2, "Мляко 1 л", GtinA)]).Groups[0].Unit);
    }

    [Fact]
    public void Different_barcodes_are_never_merged()
        => Assert.Equal(2, Plan([New(1, "Мляко 1 л", GtinA), New(2, "Мляко 1 л", GtinB)]).Groups.Count);

    [Fact]
    public void Group_with_another_barcode_is_skipped_even_through_a_member_without_one()
    {
        var plan = Plan([
            Matched(1, 70, "Мляко 1 л", 1, GtinA), Matched(2, 70, "Мляко 1 л", 1), New(3, "Мляко 1 л", GtinB)]);

        Assert.Null(Assert.Single(plan.Groups).CanonicalId);
    }

    [Fact]
    public void Quantity_is_checked_against_every_member_of_the_group()
    {
        // 0,95 л е до 10% от 1 л, но не и от 1,1 л.
        var plan = Plan([
            Matched(1, 70, "Мляко Верея 1 л", 1), Matched(2, 70, "Мляко Верея 1.1 л", 1.1m), New(3, "Мляко Верея 0.95 л")]);

        Assert.Null(Assert.Single(plan.Groups).CanonicalId);
        Assert.Empty(plan.NewReviews);
    }

    [Fact]
    public void Best_candidate_wins()
    {
        var plan = Plan([
            Matched(1, 70, "Прясно мляко Верея 1 л", 1), Matched(2, 80, "Прясно мляко Вереа 1 л", 1),
            New(3, "Прясно мляко Вереа 1 л")]);

        Assert.Equal(80, Assert.Single(plan.Groups).CanonicalId);
    }

    [Fact]
    public void Rejected_pair_excludes_the_whole_group_and_the_next_candidate_is_tried()
    {
        var plan = Plan(
            [
                Matched(1, 70, "Прясно мляко Верея 1 л", 1), Matched(2, 70, "Друго име 1 л", 1),
                Matched(3, 80, "Прясно мляко Вереа 1 л", 1), New(4, "Прясно мляко Верея 1 л"),
            ],
            new MatchReview(2, 4, 0.7m, MatchReviewStatus.Rejected));

        Assert.Equal(80, Assert.Single(plan.Groups).CanonicalId);
    }

    [Fact]
    public void Confirmed_pair_is_merged_regardless_of_similarity()
    {
        var plan = Plan([Matched(1, 70, "Нектар праскова"), New(2, "Мляко")],
            new MatchReview(1, 2, 0.6m, MatchReviewStatus.Confirmed));

        Assert.Equal(70, Assert.Single(plan.Groups).CanonicalId);
    }

    // Без количество и марка sim = 0,8 · T; две различни букви от десет дават T = 0,8 и sim = 0,64.
    [Fact]
    public void Uncertain_pair_goes_to_review_and_is_not_merged()
    {
        var plan = Plan([New(5, "абвгдежзик"), New(3, "абвгдежзлм")]);

        Assert.Equal(2, plan.Groups.Count);
        Assert.Equal(new MatchReview(3, 5, 0.64m, MatchReviewStatus.Pending), Assert.Single(plan.NewReviews));
        Assert.Equal(1, plan.Summary.ToReview);
    }

    [Theory]
    [InlineData(MatchReviewStatus.Pending)]
    [InlineData(MatchReviewStatus.Rejected)]
    public void Known_pair_does_not_enter_the_queue_again(MatchReviewStatus status)
        => Assert.Empty(Plan([New(3, "абвгдежзик"), New(5, "абвгдежзлм")], new MatchReview(3, 5, 0.64m, status)).NewReviews);

    [Fact]
    public void Pair_already_in_one_group_is_not_queued()
    {
        var plan = Plan([Matched(1, 70, "абвгдежзик"), Matched(2, 70, "абвгдежзлм"), New(3, "абвгдежзик")]);

        Assert.Equal(70, Assert.Single(plan.Groups).CanonicalId);
        Assert.Empty(plan.NewReviews);
    }

    // Категорията на общия продукт е тази от съпоставянето; вносът междувременно е сменил категорията на продукта.
    private static MatchPlan PlanAfterChange(ChainProduct[] products, params MatchReview[] reviews)
        => MatchPlanner.Plan(products, reviews, new BrandDictionary([]), new Dictionary<int, short> { [70] = 1, [80] = 2 });

    [Fact]
    public void Product_with_changed_category_is_matched_again()
    {
        var moved = Matched(2, 70, "Мляко Верея 1 л", 1) with { Category = 2 };
        var plan = PlanAfterChange(
            [Matched(1, 70, "Мляко Верея 1 л", 1), moved, Matched(3, 80, "Мляко Верея 1 л", 1) with { Category = 2 }]);

        var group = Assert.Single(plan.Groups);
        Assert.Equal(80, group.CanonicalId);
        Assert.Equal([2], MemberIds(group));
    }

    [Fact]
    public void Products_that_change_category_together_stay_together()
    {
        var plan = PlanAfterChange(
            [Matched(1, 70, "Мляко Верея 1 л", 1) with { Category = 3 }, Matched(2, 70, "Мляко Верея 1 л", 1) with { Category = 3 }]);

        var group = Assert.Single(plan.Groups);
        Assert.Equal((null, (short)3), (group.CanonicalId, group.Category));
        Assert.Equal([1, 2], MemberIds(group));
    }

    [Fact]
    public void Same_barcode_keeps_a_product_from_another_category_and_those_matched_to_it()
    {
        var plan = PlanAfterChange(
            [Matched(1, 70, "Мляко", gtin: GtinA), Matched(2, 70, "Айран", gtin: GtinA) with { Category = 2 },
             Matched(3, 70, "Айран") with { Category = 2 }]);

        Assert.Empty(plan.Groups);
    }

    [Fact]
    public void Confirmed_pair_stays_together_after_a_category_change()
    {
        var products = new[] { Matched(1, 70, "Мляко"), Matched(2, 70, "Пр. мляко") with { Category = 2 } };

        Assert.Empty(PlanAfterChange(products, new MatchReview(1, 2, 0.7m, MatchReviewStatus.Confirmed)).Groups);
        Assert.Single(PlanAfterChange(products, new MatchReview(1, 2, 0.7m, MatchReviewStatus.Pending)).Groups);
    }

    private const string Mango = "ЧАЙ АХМАД МАНГО 20Х2ГР";
    private const string Melon = "ЧАЙ АХМАД ПЪПЕШ 20Х2ГР";

    [Fact]
    public void Similar_names_with_different_words_go_to_review_and_are_not_merged()
    {
        var plan = MatchPlanner.Plan([New(1, Mango), New(2, Melon)], [], new BrandDictionary(["Ахмад"]), new Dictionary<int, short>());

        Assert.Equal(2, plan.Groups.Count);
        var review = Assert.Single(plan.NewReviews);
        Assert.Equal((1, 2, MatchReviewStatus.Pending), (review.ProductAId, review.ProductBId, review.Status));
        Assert.True(review.Sim >= ProductSimilarity.MergeThreshold);
    }

    [Fact]
    public void Different_words_do_not_stop_the_same_barcode_or_a_confirmed_pair()
    {
        Assert.Single(Plan([New(1, Mango, GtinA), New(2, Melon, GtinA)]).Groups);
        Assert.Single(Plan([New(1, Mango), New(2, Melon)], new MatchReview(1, 2, 0.8m, MatchReviewStatus.Confirmed)).Groups);
    }

    // Общото име е близо и до двата вкуса, но те не бива да се съберат през него.
    [Fact]
    public void Different_words_are_checked_against_every_member_of_the_group()
    {
        ChainProduct[] products = [New(1, "ЧАЙ АХМАД 20Х2ГР"), New(2, Mango), New(3, Melon)];
        MatchPlan PlanWith(params MatchReview[] reviews)
            => MatchPlanner.Plan(products, reviews, new BrandDictionary(["Ахмад"]), new Dictionary<int, short>());

        var plan = PlanWith();
        Assert.Equal([[1, 2], [3]], plan.Groups.Select(MemberIds));
        Assert.Equal(3, Assert.Single(plan.NewReviews).ProductBId);

        // Решението на администратора има предимство (FR-10).
        Assert.Single(PlanWith(new MatchReview(1, 3, 0.8m, MatchReviewStatus.Confirmed)).Groups);
    }

    [Fact]
    public void Only_the_closest_uncertain_pair_of_a_new_product_is_queued()
    {
        var plan = Plan([Matched(1, 70, "абвгдежклм"), Matched(2, 80, "абвгдежзлм"), Matched(3, 90, "абвгдежзлн"), New(4, "абвгдежзик")]);

        // Продукти 2 и 3 са еднакво близо: взема се по-старият.
        Assert.Equal(new MatchReview(2, 4, 0.64m, MatchReviewStatus.Pending), Assert.Single(plan.NewReviews));
    }

    // Прекъснат запис оставя продукта нов, а двойката му вече е в опашката.
    [Fact]
    public void Next_closest_pair_is_not_queued_when_the_closest_one_is_waiting()
        => Assert.Empty(Plan(
            [Matched(1, 70, "абвгдежзлм"), Matched(2, 80, "абвгдежзлн"), New(3, "абвгдежзик")],
            new MatchReview(1, 3, 0.64m, MatchReviewStatus.Pending)).NewReviews);

    // Веригата е сменила името или разпознаването е поправено: количеството се чете наново.
    [Fact]
    public void Matched_product_with_a_new_quantity_in_its_name_is_updated_in_its_group()
    {
        var plan = Plan([Matched(1, 70, "Сок Изи 0,9 л", 1), Matched(2, 70, "Сок Изи 1 л", 1)]);

        var group = Assert.Single(plan.Groups);
        Assert.Equal(70, group.CanonicalId);
        Assert.Equal(0.9m, Assert.Single(group.NewMembers).Qty);
        Assert.Equal(new MatchRunSummary(0, 0, 0, 0), plan.Summary);
    }

    [Fact]
    public void Matched_product_that_no_longer_fits_its_group_is_matched_again()
    {
        var plan = Plan([Matched(1, 70, "Сок Изи 1 л", 1), Matched(2, 70, "Сок Изи 2 л", 1)]);

        var group = Assert.Single(plan.Groups);
        Assert.Null(group.CanonicalId);
        Assert.Equal([2], MemberIds(group));
    }

    [Fact]
    public void Same_barcode_does_not_join_a_group_with_a_rejected_partner()
    {
        var plan = Plan(
            [Matched(1, 70, "Айран Верея 1 л", 1), Matched(2, 70, "Мляко Верея 1 л", 1, GtinA), New(3, "Мляко Верея 1 л", GtinA)],
            new MatchReview(1, 3, 0.7m, MatchReviewStatus.Rejected));

        Assert.Null(Assert.Single(plan.Groups).CanonicalId);
    }

    [Fact]
    public void Confirmed_pair_stays_together_when_quantities_differ_by_more_than_10_percent()
    {
        var plan = Plan([Matched(1, 70, "Сок Изи 1 л", 1), New(2, "Сок Изи 1,5 л")],
            new MatchReview(1, 2, 0.7m, MatchReviewStatus.Confirmed));

        Assert.Equal(70, Assert.Single(plan.Groups).CanonicalId);
    }

    [Fact]
    public void Confirmed_pair_with_different_units_is_not_merged()
    {
        var plan = Plan([Matched(1, 70, "Сок Изи 1 л", 1), New(2, "Сок Изи 1 кг")],
            new MatchReview(1, 2, 0.7m, MatchReviewStatus.Confirmed));

        Assert.Null(Assert.Single(plan.Groups).CanonicalId);
    }
}
