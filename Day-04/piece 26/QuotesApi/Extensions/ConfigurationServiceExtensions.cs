using Microsoft.Extensions.Options;
using QuotesApi.Configuration;

namespace QuotesApi.Extensions;

public static class ConfigurationServiceExtensions
{
    /// <summary>
    /// Typed settings other than the auth ones (those are in AddJwtAuthentication). Each class is
    /// bound to a section of configuration and checked when the app starts.
    /// </summary>
    public static IServiceCollection AddApplicationOptions(this IServiceCollection services)
    {
        services.AddSingleton<IValidateOptions<QuotesOptions>, QuotesOptionsValidator>();
        services.AddOptions<QuotesOptions>()
            .BindConfiguration(QuotesOptions.SectionName)
            .ValidateOnStart();

        // Optional section: no validator, because "not set" is a normal state (nothing is seeded).
        services.AddOptions<DevUserOptions>()
            .BindConfiguration(DevUserOptions.SectionName);

        return services;
    }
}
