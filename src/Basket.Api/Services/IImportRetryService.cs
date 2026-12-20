namespace Basket.Api.Services;

public interface IImportRetryService
{
    /// <summary>Вносът на предходния ден: при отказ до 3 повторни опита през 2 часа (FR-03).</summary>
    Task ExecuteAttemptAsync(
        DateOnly day,
        CancellationToken ct);

    /// <summary>
    /// Пропуснат по-стар ден при догонването (FR-01): един опит. Липсващ или повреден архив дава веднага
    /// „неуспешен“; при друга грешка денят остава без запис и догонването спира.
    /// </summary>
    Task ImportMissedDayAsync(
        DateOnly day,
        CancellationToken ct);

    /// <summary>Повторен внос на непълен ден по желание на администратора.</summary>
    Task RetryIncompleteAsync(
        DateOnly day,
        CancellationToken ct);
}
