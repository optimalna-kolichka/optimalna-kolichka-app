
namespace Basket.Infrastructure.Import;

public sealed class KzpCsvRow
{
    public string Ekatte { get; set; } = string.Empty;

    public string StoreName { get; set; } = string.Empty;

    public string ProductName { get; set; } = string.Empty;

    public string ProductCode { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public string RetailPrice { get; set; } = string.Empty;

    public string PromoPrice { get; set; } = string.Empty;
}
