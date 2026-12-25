using Microsoft.Extensions.Options;

namespace QuotesApi.Auth;

/// <summary>
/// Checks the "Entra" settings at startup: a typo in a GUID should stop the app, not turn every
/// SPA request into a 401. A class so each rule can be unit-tested; reports every broken rule.
/// </summary>
public sealed class EntraOptionsValidator : IValidateOptions<EntraOptions>
{
    public ValidateOptionsResult Validate(string? name, EntraOptions options)
    {
        var failures = new List<string>();

        if (!Guid.TryParse(options.TenantId, out _))
            failures.Add("Entra:TenantId must be the Directory (tenant) ID GUID from the Entra app registration.");

        if (!Guid.TryParse(options.ClientId, out _))
            failures.Add("Entra:ClientId must be the Application (client) ID GUID of the API's app registration.");

        if (string.IsNullOrWhiteSpace(options.AppIdUri))
            failures.Add("Entra:AppIdUri is required (the Application ID URI, e.g. api://<client-id>).");

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
