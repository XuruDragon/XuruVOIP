using XuruVoipClient.Controllers;
using XuruVoipClient.Models;

namespace XuruVoipClient.Tests;

/// <summary>Runs UI work inline on the calling thread.</summary>
internal sealed class InlineUiDispatcher : IUiDispatcher
{
    public void Run(Action action, string context) => action();

    public void RunAsync(Func<Task> action, string context) => action().GetAwaiter().GetResult();
}

/// <summary>Timer that only ticks when <see cref="Fire"/> is called.</summary>
internal sealed class ManualUiTimer : IUiTimer
{
    public TimeSpan Interval { get; set; }
    public bool IsEnabled { get; private set; }
    public event EventHandler? Tick;
    public void Start() => IsEnabled = true;
    public void Stop() => IsEnabled = false;
    public void Fire() => Tick?.Invoke(this, EventArgs.Empty);
}

/// <summary>Records the positions sent to the server.</summary>
internal sealed class RecordingPositionSender : IPositionSender
{
    public List<PlayerPosition> Sent { get; } = new();
    public int ClearCount { get; private set; }

    public Task SendPositionAsync(PlayerPosition pos)
    {
        Sent.Add(pos);
        return Task.CompletedTask;
    }

    public Task SendPositionClearAsync()
    {
        ClearCount++;
        return Task.CompletedTask;
    }
}
