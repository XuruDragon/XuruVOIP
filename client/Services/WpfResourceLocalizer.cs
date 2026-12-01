using System.Windows;

namespace XuruVoipClient.Services;

/// <summary>
/// <see cref="ILocalizer"/> backed by the resources of the running WPF application (the merged Strings.*.xaml
/// dictionary selected by <see cref="App.SetLanguage"/>). The application is resolved on each lookup, so a
/// language change applies immediately. Without a running application every key is unknown.
/// </summary>
public sealed class WpfResourceLocalizer : ILocalizer
{
    public string? TryGet(string key) => Application.Current?.TryFindResource(key) as string;
}
