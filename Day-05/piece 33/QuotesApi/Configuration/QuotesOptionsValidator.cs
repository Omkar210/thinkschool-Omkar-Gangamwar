using Microsoft.Extensions.Options;

namespace QuotesApi.Configuration;

/// <summary>
/// Checks the "Quotes" settings. Runs at startup (ValidateOnStart) and again whenever the options
/// are rebuilt after a configuration change: a bad value then fails the request that reads it,
/// with this message, instead of being used silently.
/// </summary>
public sealed class QuotesOptionsValidator : IValidateOptions<QuotesOptions>
{
    public ValidateOptionsResult Validate(string? name, QuotesOptions options)
    {
        if (options.MaxPageSize < 1 || options.MaxPageSize > QuotesOptions.HighestAllowedMaxPageSize)
        {
            return ValidateOptionsResult.Fail(
                $"Quotes:MaxPageSize must be between 1 and {QuotesOptions.HighestAllowedMaxPageSize}, but was {options.MaxPageSize}.");
        }

        return ValidateOptionsResult.Success;
    }
}
