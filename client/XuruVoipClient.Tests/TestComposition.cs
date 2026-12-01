using XuruVoipClient.Composition;
using XuruVoipClient.Controllers;
using XuruVoipClient.Services;
using XuruVoipClient.ViewModels;

namespace XuruVoipClient.Tests;

/// <summary>Builds view models through the composition root (configuration paths redirected by <see cref="TestEnvironment"/>).</summary>
internal static class TestComposition
{
    /// <summary>View model wired with the production implementations (WPF localizer, dispatcher and timers).</summary>
    internal static MainViewModel CreateViewModel() => AppComposition.Create().ViewModel;

    /// <summary>
    /// View model with a fake localizer, an inline dispatcher and manual timers; services are the real ones.
    /// </summary>
    internal static MainViewModel CreateViewModel(ILocalizer localizer, IUiDispatcher? ui = null, List<ManualUiTimer>? timers = null)
    {
        return AppComposition.Create(
            localizer,
            ui ?? new InlineUiDispatcher(),
            () =>
            {
                var timer = new ManualUiTimer();
                timers?.Add(timer);
                return timer;
            }).ViewModel;
    }
}
