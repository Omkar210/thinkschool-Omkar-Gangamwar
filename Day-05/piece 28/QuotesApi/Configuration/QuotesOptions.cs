namespace QuotesApi.Configuration;

/// <summary>
/// Settings for the quotes endpoints, bound from the "Quotes" configuration section.
/// Read per request through IOptionsSnapshot, so editing the setting (an App Service setting, or a
/// reloading settings file) applies to the next request without restarting the app.
/// </summary>
public sealed class QuotesOptions
{
    public const string SectionName = "Quotes";

    public const int DefaultMaxPageSize = 100;

    /// <summary>A ceiling so a typo in configuration cannot allow a million-row page.</summary>
    public const int HighestAllowedMaxPageSize = 1000;

    /// <summary>The largest "size" GET /api/quotes accepts.</summary>
    public int MaxPageSize { get; set; } = DefaultMaxPageSize;
}
