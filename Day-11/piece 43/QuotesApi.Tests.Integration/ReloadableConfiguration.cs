using Microsoft.Extensions.Configuration;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// A configuration source a test can change while the app is running, then announce the change
/// (like a settings file being edited with reloadOnChange). Added last, so it wins over the
/// other sources. Avoids waiting on a real file watcher, which would make tests slow and flaky.
/// </summary>
public sealed class ReloadableConfiguration : ConfigurationProvider, IConfigurationSource
{
    public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

    public void Change(string key, string value)
    {
        Data[key] = value;
        OnReload(); // tells the options system the configuration changed
    }
}
