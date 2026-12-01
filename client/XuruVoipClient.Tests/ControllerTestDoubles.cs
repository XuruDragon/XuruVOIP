using XuruVoipClient.Controllers;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

/// <summary>Runs UI work inline on the calling thread.</summary>
internal sealed class InlineUiDispatcher : IUiDispatcher
{
    public void Run(Action action, string context) => action();

    public void RunAsync(Func<Task> action, string context) => action().GetAwaiter().GetResult();

    public void Post(Action action) => action();

    public void BeginInvoke(Action action) => action();

    public void Invoke(Action action) => action();

    public Task InvokeAsync(Func<Task> action) => action();
}

/// <summary>Localizer backed by a dictionary; unknown keys return null (the caller fallback applies).</summary>
internal sealed class FakeLocalizer : ILocalizer
{
    private readonly Dictionary<string, string> _strings;

    public FakeLocalizer(Dictionary<string, string>? strings = null)
    {
        _strings = strings ?? new Dictionary<string, string>();
    }

    public string? TryGet(string key) => _strings.TryGetValue(key, out var value) ? value : null;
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
