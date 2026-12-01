namespace XuruVoipClient.Controllers;

/// <summary>
/// Marshals work to the UI thread. Controllers receive it through their constructor so they can be tested
/// without a WPF dispatcher.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread. Called from the UI thread it runs inline; from any other
    /// thread it is queued without blocking the caller. Exceptions are logged with <paramref name="context"/>.
    /// </summary>
    void Run(Action action, string context);

    /// <summary>
    /// Asynchronous variant of <see cref="Run"/>: the returned task is always observed so exceptions thrown
    /// after an await are logged instead of being lost.
    /// </summary>
    void RunAsync(Func<Task> action, string context);
}
