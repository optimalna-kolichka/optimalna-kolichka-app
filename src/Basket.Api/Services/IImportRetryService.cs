namespace Basket.Api.Services;

public interface IImportRetryService
{
    Task ExecuteAttemptAsync(
        DateOnly day,
        CancellationToken ct);

    Task RetryIncompleteAsync(
        DateOnly day,
        CancellationToken ct);
}