using Microsoft.Extensions.Options;

namespace QuotesApi.Auth;

/// <summary>
/// Checks the "Jwt" settings when the app starts (registered with ValidateOnStart), so a missing
/// or weak signing key stops startup with a clear message instead of failing on the first login.
/// A class rather than inline .Validate(...) lambdas, so every rule can be unit-tested directly.
/// Reports every broken rule at once, not just the first.
/// </summary>
public sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
            failures.Add("Jwt:Issuer is required.");

        if (string.IsNullOrWhiteSpace(options.Audience))
            failures.Add("Jwt:Audience is required.");

        if (options.GetSigningKeyBytes().Length < JwtOptions.MinimumKeyBytes)
        {
            failures.Add(
                "Jwt:SigningKey must be base64 of at least 32 random bytes (256 bits). " +
                "Set it with 'dotnet user-secrets set Jwt:SigningKey <key>' or the Jwt__SigningKey environment variable.");
        }

        if (options.AccessTokenMinutes <= 0 || options.RefreshTokenDays <= 0)
            failures.Add("Jwt token lifetimes must be positive.");

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
