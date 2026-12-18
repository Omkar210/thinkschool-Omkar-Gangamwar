using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Security.KeyVault.Secrets;

namespace QuotesApi.Extensions;

public static class KeyVaultConfigurationExtensions
{
    /// <summary>
    /// The vault's address, e.g. https://my-vault.vault.azure.net/ . Not a secret, but it is set
    /// per environment (environment variable KeyVault__Uri, or user-secrets), not hardcoded.
    /// </summary>
    public const string VaultUriSetting = "KeyVault:Uri";

    /// <summary>
    /// Adds the secrets of an Azure Key Vault as configuration, so a secret is read exactly like
    /// any other setting. Key Vault secret names cannot contain ':', so "--" stands for it: the
    /// secret "ApplicationInsights--ConnectionString" is configuration key
    /// "ApplicationInsights:ConnectionString".
    ///
    /// With no vault address (local development, tests) it does nothing. With a vault it fails
    /// the startup if the vault cannot be read (for example the identity lacks the "Key Vault
    /// Secrets User" role), rather than running silently without the secrets.
    ///
    /// Who is asking: the credential. In production that is the app's managed identity; on a
    /// developer machine it is the account signed in with "az login" (DefaultAzureCredential
    /// tries these in turn). No password or key is stored anywhere in the app.
    /// </summary>
    public static IConfigurationBuilder AddKeyVaultSecrets(
        this IConfigurationBuilder configuration,
        string? vaultUri,
        TokenCredential credential,
        SecretClientOptions? clientOptions = null)
    {
        if (string.IsNullOrWhiteSpace(vaultUri))
        {
            return configuration;
        }

        // A secret must never travel over plain http, and a typo must not quietly mean "no vault".
        if (!Uri.TryCreate(vaultUri, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"{VaultUriSetting} must be an absolute https URL such as https://my-vault.vault.azure.net/, but was '{vaultUri}'.");
        }

        var client = new SecretClient(uri, credential, clientOptions ?? new SecretClientOptions());
        return configuration.AddAzureKeyVault(client, new AzureKeyVaultConfigurationOptions());
    }
}
