namespace Basket.Domain.Models;

/// <summary>ImportRuns.Status (т. 4.1.1): Pending очаква повторен опит; Success; Incomplete липсват вериги или обекти; Failed.</summary>
public enum ImportStatus : short { Pending = 0, Success = 1, Incomplete = 2, Failed = 3 }

/// <summary>Резултат от IPriceImporter.ImportDayAsync (FR-01 до FR-04).</summary>
public record ImportResult(
    DateOnly Day,
    ImportStatus Status,
    short Attempts,
    int Chains,
    int Stores,
    int Rows,
    IReadOnlyDictionary<string, int> Rejected,
    int StoresNoGeo,
    string? Error);
