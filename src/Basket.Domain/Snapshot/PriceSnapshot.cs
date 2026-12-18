using Basket.Domain.Models;
using Basket.Domain.Optimization;

namespace Basket.Domain.Snapshot;

/// <summary>Продукт на верига за снимката: общ продукт с неговата мерна единица и количество (FR-08).</summary>
public record SnapshotProduct(int ChainProductId, int? CanonicalId, UnitOfMeasure? CanonicalUnit, decimal? Qty, UnitOfMeasure? Unit, string Name = "");

/// <summary>Отпечатък на ChainImportDays: последният ден, брой записи и сума на редовете.</summary>
public record ImportStamp(DateOnly? LastDay, int ChainDays, long Rows);

/// <summary>Текущата цена в обект: ефективната (в промоция, ако има) и оценката на промоцията.</summary>
public record SnapshotPrice(int StoreId, int ChainProductId, decimal Price, PromoClass? PromoClass);

/// <summary>
/// Неизменна снимка на последните цени (т. 4.1.2): за всеки обект масив от записи, подреден по ChainProductId,
/// и индекс по CanonicalId (само членовете с разпознато количество) за „всеки еквивалент“.
/// Обратните индекси ChainProductId → обекти и CanonicalId → обекти са за подбора на кандидатите и диагностиката.
/// Цените се пазят в центове, за да е снимката малка.
/// </summary>
public sealed class PriceSnapshot
{
    private readonly Dictionary<int, ProductInfo> _products;
    private readonly Dictionary<int, StoreTable> _stores;
    private readonly Dictionary<int, int[]> _storesByProduct;
    private readonly Dictionary<int, int[]> _storesByCanonical;
    private readonly Dictionary<int, string> _names;
    private readonly IReadOnlyDictionary<int, string> _canonicalNames;

    private PriceSnapshot(
        DateOnly? pricesDate,
        Dictionary<int, ProductInfo> products,
        Dictionary<int, StoreTable> stores,
        Dictionary<int, int[]> storesByProduct,
        Dictionary<int, int[]> storesByCanonical,
        Dictionary<int, string> names,
        IReadOnlyDictionary<int, string> canonicalNames)
    {
        _names = names;
        _canonicalNames = canonicalNames;
        PricesDate = pricesDate;
        _products = products;
        _stores = stores;
        _storesByProduct = storesByProduct;
        _storesByCanonical = storesByCanonical;
    }

    public static PriceSnapshot Empty { get; } = new(null, [], [], [], [], [], new Dictionary<int, string>());

    /// <summary>Последният внесен ден; null, докато няма внесени цени.</summary>
    public DateOnly? PricesDate { get; }

    /// <summary>Брой записи (обект, продукт).</summary>
    public int PriceCount => _stores.Values.Sum(t => t.ProductIds.Length);

    public static async Task<PriceSnapshot> BuildAsync(
        DateOnly? pricesDate,
        IEnumerable<SnapshotProduct> products,
        IAsyncEnumerable<SnapshotPrice> prices,
        CancellationToken ct,
        IReadOnlyDictionary<int, string>? canonicalNames = null)
    {
        var info = new Dictionary<int, ProductInfo>();
        var names = new Dictionary<int, string>();
        foreach (var p in products)
        {
            info[p.ChainProductId] = new ProductInfo(p.CanonicalId, p.CanonicalUnit, p.Qty, p.Unit);
            names[p.ChainProductId] = p.Name;
        }

        var rows = new Dictionary<int, List<(int ProductId, int Cents, PromoClass? Promo)>>();
        await foreach (var price in prices.WithCancellation(ct))
        {
            if (!info.ContainsKey(price.ChainProductId))
                continue;   // продукт на тестова верига или непознат
            if (!rows.TryGetValue(price.StoreId, out var list))
                rows[price.StoreId] = list = [];
            if (ToCents(price.Price) is not { } cents)
                continue;   // невъзможна цена за хранителен продукт
            list.Add((price.ChainProductId, cents, price.PromoClass));
        }

        var stores = new Dictionary<int, StoreTable>(rows.Count);
        var byProduct = new Dictionary<int, List<int>>();
        var byCanonical = new Dictionary<int, List<int>>();

        foreach (var (storeId, list) in rows.OrderBy(r => r.Key))
        {
            // При повторен отворен интервал за същия продукт остава по-ниската цена (еднозначно).
            list.Sort((a, b) => a.ProductId != b.ProductId ? a.ProductId.CompareTo(b.ProductId) : a.Cents.CompareTo(b.Cents));
            var table = StoreTable.Create(list, info);
            stores[storeId] = table;

            foreach (var productId in table.ProductIds)
                Add(byProduct, productId, storeId);
            for (var j = 0; j < table.CanonicalIds.Length; j++)
            {
                if (j == 0 || table.CanonicalIds[j] != table.CanonicalIds[j - 1])
                    Add(byCanonical, table.CanonicalIds[j], storeId);
            }
        }

        return new PriceSnapshot(
            pricesDate,
            info,
            stores,
            byProduct.ToDictionary(e => e.Key, e => e.Value.ToArray()),
            byCanonical.ToDictionary(e => e.Key, e => e.Value.ToArray()),
            names,
            canonicalNames ?? new Dictionary<int, string>());
    }

    /// <summary>Общият продукт на продукт на верига; null, ако продуктът не е в снимката или не е съпоставен.</summary>
    public int? CanonicalOf(int chainProductId)
        => _products.TryGetValue(chainProductId, out var p) ? p.CanonicalId : null;

    /// <summary>Наименованието на позицията: на продукта на веригата или на общия продукт.</summary>
    public string ProductName(BasketItem item)
    {
        if (item.AnyEquivalent)
            return item.CanonicalId is { } c && _canonicalNames.TryGetValue(c, out var canonical) ? canonical : "";
        return item.ChainProductId is { } p && _names.TryGetValue(p, out var name) ? name : "";
    }

    /// <summary>
    /// P[i][s] за една позиция в един обект (FR-15); null, ако позицията липсва там.
    /// Конкретен продукт: m_i опаковки. „Всеки еквивалент“: най-ниската сума за цели опаковки,
    /// които покриват m_i, сред членовете на общия продукт с разпознато количество.
    /// </summary>
    public PriceCell? Cell(int storeId, BasketItem item)
    {
        if (!_stores.TryGetValue(storeId, out var table))
            return null;

        if (!item.AnyEquivalent)
        {
            if (item.ChainProductId is not { } productId)
                return null;
            var j = Array.BinarySearch(table.ProductIds, productId);
            if (j < 0)
                return null;
            var pack = FromCents(table.Cents[j]);
            return new PriceCell(productId, pack, UnitPrice(productId, pack), item.Quantity,
                Money.Round(item.Quantity * pack), table.Promo[j]);
        }

        if (item.CanonicalId is not { } canonicalId)
            return null;

        var first = LowerBound(table.CanonicalIds, canonicalId);
        PriceCell? best = null;
        for (var c = first; c < table.CanonicalIds.Length && table.CanonicalIds[c] == canonicalId; c++)
        {
            var j = table.CanonicalPositions[c];
            var productId = table.ProductIds[j];
            var qty = _products[productId].Qty!.Value;
            var pack = FromCents(table.Cents[j]);
            var packs = Math.Ceiling(item.Quantity / qty);
            var cost = Money.Round(packs * pack);

            // При равна сума остава продуктът с по-малък идентификатор (подредени са по него).
            if (best is null || cost < best.Cost)
                best = new PriceCell(productId, pack, UnitPrice(productId, pack), packs, cost, table.Promo[j]);
        }
        return best;
    }

    /// <summary>Обектите, които предлагат позицията (обратните индекси от т. 4.1.2), подредени по идентификатор.</summary>
    public IReadOnlyList<int> StoresOffering(BasketItem item)
    {
        int[]? stores = null;
        if (item.AnyEquivalent)
        {
            if (item.CanonicalId is { } canonicalId)
                _storesByCanonical.TryGetValue(canonicalId, out stores);
        }
        else if (item.ChainProductId is { } productId)
        {
            _storesByProduct.TryGetValue(productId, out stores);
        }
        return stores ?? [];
    }

    private decimal? UnitPrice(int productId, decimal pack)
    {
        var p = _products[productId];
        return HasQuantity(p) ? Math.Round(pack / p.Qty!.Value, 2, MidpointRounding.AwayFromZero) : null;
    }

    /// <summary>Разпознато количество (FR-08): q > 0 в кг, л или бр.</summary>
    private static bool HasQuantity(ProductInfo p)
        => p.Qty is > 0 && p.Unit is UnitOfMeasure.Kg or UnitOfMeasure.L or UnitOfMeasure.Pc;

    private static int? ToCents(decimal price)
    {
        var cents = Math.Round(price * 100, MidpointRounding.AwayFromZero);
        return cents is > 0 and <= int.MaxValue ? (int)cents : null;
    }

    private static decimal FromCents(int cents) => cents / 100m;

    private static int LowerBound(int[] sorted, int value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (sorted[mid] < value)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    private static void Add(Dictionary<int, List<int>> index, int key, int storeId)
    {
        if (!index.TryGetValue(key, out var list))
            index[key] = list = [];
        list.Add(storeId);   // обектите идват подредени, затова списъкът остава подреден
    }

    private readonly record struct ProductInfo(int? CanonicalId, UnitOfMeasure? CanonicalUnit, decimal? Qty, UnitOfMeasure? Unit);

    /// <summary>Член за „всеки еквивалент“: с разпознато количество в мерната единица на общия продукт (FR-11).</summary>
    private static bool IsEquivalentMember(ProductInfo p)
        => p.CanonicalId is not null && HasQuantity(p) && p.Unit == p.CanonicalUnit;

    /// <summary>Записите на един обект: успоредни масиви, подредени по ChainProductId.</summary>
    private sealed class StoreTable
    {
        public required int[] ProductIds { get; init; }
        public required int[] Cents { get; init; }
        public required PromoClass?[] Promo { get; init; }

        /// <summary>CanonicalId на членовете с разпознато количество, подредени по (CanonicalId, ChainProductId).</summary>
        public required int[] CanonicalIds { get; init; }

        /// <summary>Позицията на всеки от тях в ProductIds.</summary>
        public required int[] CanonicalPositions { get; init; }

        public static StoreTable Create(
            List<(int ProductId, int Cents, PromoClass? Promo)> rows,
            Dictionary<int, ProductInfo> info)
        {
            // Повторен запис за същия продукт не се очаква; остава първият (по-евтиният).
            var unique = new List<(int ProductId, int Cents, PromoClass? Promo)>(rows.Count);
            foreach (var row in rows)
            {
                if (unique.Count == 0 || unique[^1].ProductId != row.ProductId)
                    unique.Add(row);
            }

            var canonical = new List<(int CanonicalId, int Position)>();
            for (var j = 0; j < unique.Count; j++)
            {
                var p = info[unique[j].ProductId];
                if (IsEquivalentMember(p))
                    canonical.Add((p.CanonicalId!.Value, j));
            }
            canonical.Sort();   // по CanonicalId, после по позиция, т.е. по ChainProductId

            return new StoreTable
            {
                ProductIds = unique.Select(r => r.ProductId).ToArray(),
                Cents = unique.Select(r => r.Cents).ToArray(),
                Promo = unique.Select(r => r.Promo).ToArray(),
                CanonicalIds = canonical.Select(c => c.CanonicalId).ToArray(),
                CanonicalPositions = canonical.Select(c => c.Position).ToArray(),
            };
        }
    }
}
