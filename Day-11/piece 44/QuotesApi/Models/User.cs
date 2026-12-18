namespace QuotesApi.Models;

/// <summary>
/// Someone who can sign in. Only the BCrypt hash of the password is stored, never the password.
/// </summary>
public sealed class User
{
    public const int EmailMaxLength = 256;

    // Used by EF Core when loading from the database.
    private User()
    {
        Email = string.Empty;
        PasswordHash = string.Empty;
    }

    public User(string email, string passwordHash)
    {
        Email = NormalizeEmail(email);
        PasswordHash = passwordHash;
    }

    public int Id { get; private set; }

    /// <summary>Stored trimmed and lower-case, so "Me@X.com" and "me@x.com" are one user.</summary>
    public string Email { get; private set; }

    public string PasswordHash { get; private set; }

    public static string NormalizeEmail(string email)
    {
        return email.Trim().ToLowerInvariant();
    }
}
