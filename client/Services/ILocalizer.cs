namespace XuruVoipClient.Services;

/// <summary>
/// Looks up localized UI strings by resource key. Injected into non-view code so it does not depend on the
/// WPF application object and can be tested with a fake.
/// </summary>
public interface ILocalizer
{
    /// <summary>Returns the localized string for <paramref name="key"/>, or null when the key is unknown.</summary>
    string? TryGet(string key);

    /// <summary>Returns the localized string for <paramref name="key"/>, or <paramref name="fallback"/> when the key is unknown.</summary>
    string Get(string key, string fallback) => TryGet(key) ?? fallback;
}
