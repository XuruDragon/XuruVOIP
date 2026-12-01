using System.Windows;
using XuruVoipClient.Services;

namespace XuruVoipClient.Controllers;

/// <summary>
/// <see cref="IUiDispatcher"/> backed by the WPF application dispatcher. Without a running application
/// (unit tests) the work runs inline on the calling thread.
/// </summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    public void Run(Action action, string context)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                LogService.Error($"UI handler failed ({context})", ex);
            }
            return;
        }

        if (dispatcher.HasShutdownStarted) return;
        var operation = dispatcher.InvokeAsync(action);
        operation.Task.ContinueWith(
            t => LogService.Error($"UI handler failed ({context})", t.Exception?.GetBaseException()),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    public void RunAsync(Func<Task> action, string context)
    {
        var dispatcher = Application.Current?.Dispatcher;
        Task task;
        try
        {
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                task = action();
            }
            else
            {
                if (dispatcher.HasShutdownStarted) return;
                task = dispatcher.InvokeAsync(action).Task.Unwrap();
            }
        }
        catch (Exception ex)
        {
            LogService.Error($"UI handler failed ({context})", ex);
            return;
        }

        task.ContinueWith(
            t => LogService.Error($"UI handler failed ({context})", t.Exception?.GetBaseException()),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    public void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            dispatcher.BeginInvoke(action);
        }
        catch (Exception)
        {
            action();
        }
    }

    public void BeginInvoke(Action action)
    {
        Application.Current?.Dispatcher.BeginInvoke(action);
    }

    public void Invoke(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            action();
            return;
        }
        dispatcher.Invoke(action);
    }

    public Task InvokeAsync(Func<Task> action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            return action();
        }
        return dispatcher.InvokeAsync(action).Task.Unwrap();
    }
}
