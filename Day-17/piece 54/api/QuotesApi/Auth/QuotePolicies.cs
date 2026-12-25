using System.Security.Claims;

namespace QuotesApi.Auth;

/// <summary>
/// Names of the authorization policies and the claim rules behind them. Endpoints ask for a
/// policy by name ("can this caller edit quotes?") and never look at roles or claims directly,
/// so changing who gets the permission doesn't touch any endpoint.
/// </summary>
public static class QuotePolicies
{
    /// <summary>Create or delete quotes: needs the <see cref="WriteScope"/> scope.</summary>
    public const string CanEditQuotes = "can-edit-quotes";

    /// <summary>Delete one particular quote: only the user who created it.</summary>
    public const string CanDeleteOwnQuote = "can-delete-own-quote";

    /// <summary>Create collections or change their items: needs the <see cref="WriteScope"/> scope.</summary>
    public const string CanEditCollections = "can-edit-collections";

    /// <summary>Change one particular collection's items: only the user who created it.</summary>
    public const string CanChangeOwnCollection = "can-change-own-collection";

    /// <summary>The delegated permission (OAuth2 scope) for writing quotes.</summary>
    public const string WriteScope = "quotes.write";

    /// <summary>
    /// True if the caller's token grants <paramref name="scope"/>.
    ///
    /// Why not policy.RequireClaim("scope", "quotes.write")? Two reasons, both covered by tests:
    ///   - Entra calls the claim "scp"; our own tokens (and RFC 9068) call it "scope".
    ///   - Both put every granted scope in ONE space-separated value, e.g.
    ///     "access_as_user quotes.write". RequireClaim compares the whole value, so it would
    ///     refuse a user who has quotes.write plus any other scope.
    /// Scope values are case-sensitive, so the comparison is ordinal.
    /// </summary>
    public static bool HasScope(ClaimsPrincipal user, string scope)
    {
        foreach (Claim claim in user.Claims)
        {
            if (claim.Type != "scope" && claim.Type != "scp")
                continue;

            string[] grantedScopes = claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (Array.IndexOf(grantedScopes, scope) >= 0)
                return true;
        }

        return false;
    }
}
