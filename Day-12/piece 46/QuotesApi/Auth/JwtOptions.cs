namespace QuotesApi.Auth;

/// <summary>
/// Settings for the tokens this API issues, bound from the "Jwt" configuration section.
/// Issuer, Audience and the lifetimes are in appsettings.json. SigningKey is a secret: it comes
/// from user-secrets in development and an environment variable (Jwt__SigningKey) elsewhere,
/// never from a file in the repository.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>HS256 needs at least a 256-bit (32-byte) key.</summary>
    public const int MinimumKeyBytes = 32;

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;

    /// <summary>Base64 text of at least 32 random bytes.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;

    /// <summary>The key as bytes, or an empty array if it is missing or not valid base64.</summary>
    public byte[] GetSigningKeyBytes()
    {
        try
        {
            return Convert.FromBase64String(SigningKey);
        }
        catch (FormatException)
        {
            return [];
        }
    }
}
