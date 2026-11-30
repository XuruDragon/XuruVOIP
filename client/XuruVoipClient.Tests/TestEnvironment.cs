using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using XuruVoipClient.Services;
using XuruVoipClient.ViewModels;

namespace XuruVoipClient.Tests;

/// <summary>
/// Redirects every %AppData%\XuruVoip path to a per-run temp directory before any test runs.
/// </summary>
internal static class TestEnvironment
{
    private static readonly string RootDir = Path.Combine(Path.GetTempPath(), "XuruVoipClient.Tests");

    internal static readonly string AppDataDir = Path.Combine(RootDir, Guid.NewGuid().ToString("N"));

    private static readonly PropertyInfo AppViewModelProperty =
        typeof(App).GetProperty(nameof(App.ViewModel), BindingFlags.Public | BindingFlags.Static)
        ?? throw new InvalidOperationException("App.ViewModel property not found");

    [ModuleInitializer]
    internal static void Initialize()
    {
        DeleteStaleRunDirectories();
        Directory.CreateDirectory(AppDataDir);

        ConfigService.ConfigDir = AppDataDir;
        ConfigService.ConfigPath = Path.Combine(AppDataDir, "config.json");
        LogService.LogDir = AppDataDir;
        SpeechToTextService.ModelDir = Path.Combine(AppDataDir, "models");

        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDeleteDirectory(AppDataDir);
    }

    /// <summary>
    /// Sets App.ViewModel and restores the previous value when disposed.
    /// </summary>
    internal static IDisposable UseAppViewModel(MainViewModel? vm)
    {
        var previous = AppViewModelProperty.GetValue(null);
        AppViewModelProperty.SetValue(null, vm);
        return new Restore(() => AppViewModelProperty.SetValue(null, previous));
    }

    private static void DeleteStaleRunDirectories()
    {
        try
        {
            if (!Directory.Exists(RootDir)) return;
            foreach (var dir in Directory.GetDirectories(RootDir))
            {
                if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-1))
                    TryDeleteDirectory(dir);
            }
        }
        catch { }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
