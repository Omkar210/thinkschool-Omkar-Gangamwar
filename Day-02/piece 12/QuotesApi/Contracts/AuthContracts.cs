using System.Text.Json.Serialization;

namespace QuotesApi.Contracts;

public record LoginRequest(string? Email, string? Password);

/// <summary>
/// snake_case names, as the assignment and the OAuth 2 token response (RFC 6749) use.
/// </summary>
public record LoginResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);
