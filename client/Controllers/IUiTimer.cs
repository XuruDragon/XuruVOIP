using System.Windows.Threading;

namespace XuruVoipClient.Controllers;

/// <summary>Periodic timer whose ticks run on the UI thread. Abstracted so controllers are testable.</summary>
public interface IUiTimer
{
    TimeSpan Interval { get; set; }
    bool IsEnabled { get; }
    event EventHandler? Tick;
    void Start();
    void Stop();
}

/// <summary><see cref="IUiTimer"/> backed by a <see cref="DispatcherTimer"/> of the creating thread.</summary>
public sealed class DispatcherUiTimer : IUiTimer
{
    private readonly DispatcherTimer _timer = new();

    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    public bool IsEnabled => _timer.IsEnabled;

    public event EventHandler? Tick
    {
        add => _timer.Tick += value;
        remove => _timer.Tick -= value;
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();
}
