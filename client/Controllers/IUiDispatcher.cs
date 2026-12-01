namespace XuruVoipClient.Controllers;

/// <summary>
/// Marshals work to the UI thread. Controllers and the view model receive it through their constructor so they
/// can be tested without a WPF dispatcher.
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

    /// <summary>
    /// Runs <paramref name="action"/> inline when called from the UI thread, when there is no UI dispatcher or
    /// when its shutdown has started; otherwise queues it without waiting (and runs it inline if queuing fails).
    /// Exceptions are not caught.
    /// </summary>
    void Post(Action action);

    /// <summary>
    /// Always queues <paramref name="action"/> on the UI dispatcher without waiting, even from the UI thread.
    /// Does nothing when there is no UI dispatcher.
    /// </summary>
    void BeginInvoke(Action action);

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread and waits for it. Without a UI dispatcher it runs inline.
    /// </summary>
    void Invoke(Action action);

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread and returns the task it produces. Without a UI dispatcher
    /// it runs inline.
    /// </summary>
    Task InvokeAsync(Func<Task> action);
}
