using Basket.Domain.Models;

namespace Basket.Domain.Interfaces;

/// <summary>Внос на един ден от КЗП (FR-01 до FR-04, т. 4.1.1).</summary>
public interface IPriceImporter
{
    Task<ImportResult> ImportDayAsync(DateOnly day, CancellationToken ct);
}
