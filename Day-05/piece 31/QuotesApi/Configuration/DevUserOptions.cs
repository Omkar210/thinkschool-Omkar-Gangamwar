namespace QuotesApi.Configuration;

/// <summary>
/// The optional "DevUser" settings: a login created at startup in Development, so you can sign in
/// locally (there is no sign-up endpoint). Both values are secrets-in-spirit: set them with
/// 'dotnet user-secrets', never in appsettings.json.
/// </summary>
public sealed class DevUserOptions
{
    public const string SectionName = "DevUser";

    /// <summary>
    /// C# 14 "field" keyword: inside a property accessor, "field" is the hidden variable the
    /// compiler creates for an auto-property. It lets this property clean its value on the way in
    /// without a separate private field. (Before C# 14 you had to declare the field yourself.)
    /// </summary>
    public string Email
    {
        get;
        set => field = value?.Trim() ?? string.Empty;
    } = string.Empty;

    /// <summary>Kept exactly as given: spaces can be part of a real password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>True only when both an email and a password are present.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Email) && !string.IsNullOrEmpty(Password);
}
