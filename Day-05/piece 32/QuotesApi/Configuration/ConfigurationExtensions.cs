using Microsoft.Extensions.Configuration;

namespace QuotesApi.Configuration;

/// <summary>
/// Helpers for IConfiguration written as a C# 14 "extension block": one block says "these members
/// extend an IConfiguration", and the members inside use the name "configuration" for it.
/// (Before C# 14 every method was a static method with a "this IConfiguration configuration"
/// first parameter. It is like adding methods to a Python class from outside.)
/// </summary>
public static class ConfigurationExtensions
{
    extension(IConfiguration configuration)
    {
        /// <summary>True when the setting exists and is not empty or only spaces.</summary>
        public bool HasValue(string key) => !string.IsNullOrWhiteSpace(configuration[key]);

        /// <summary>The value of the first of these settings that has one, or null.</summary>
        public string? FirstValue(params string[] keys)
        {
            foreach (string key in keys)
            {
                if (configuration.HasValue(key))
                    return configuration[key];
            }

            return null;
        }
    }
}
