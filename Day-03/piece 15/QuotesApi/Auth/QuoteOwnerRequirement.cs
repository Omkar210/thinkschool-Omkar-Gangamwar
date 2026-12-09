using Microsoft.AspNetCore.Authorization;
using QuotesApi.Models;

namespace QuotesApi.Auth;

/// <summary>
/// "The caller created this quote." A rule that a claim alone can't answer: it needs the quote
/// itself, so it is checked against a loaded quote with
/// IAuthorizationService.AuthorizeAsync(user, quote, QuotePolicies.CanDeleteOwnQuote).
/// The requirement is only a marker; <see cref="QuoteOwnerAuthorizationHandler"/> does the work.
/// </summary>
public sealed class QuoteOwnerRequirement : IAuthorizationRequirement;

/// <summary>
/// Decides <see cref="QuoteOwnerRequirement"/> for one quote. Registered in DI, so it can take
/// services in its constructor; here it takes a logger so refused attempts leave a trace.
///
/// The handler either calls Succeed or does nothing. Doing nothing leaves the requirement
/// unmet, so the policy fails (403). It never calls Fail, which would also veto any other
/// handler that might allow the request later (for example an admin rule).
/// </summary>
public sealed class QuoteOwnerAuthorizationHandler(ILogger<QuoteOwnerAuthorizationHandler> logger)
    : AuthorizationHandler<QuoteOwnerRequirement, Quote>
{
    public static readonly EventId DeleteDenied = new(4002, "QuoteDeleteDenied");

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        QuoteOwnerRequirement requirement,
        Quote quote)
    {
        string? callerId = CallerIdentity.GetOwnerId(context.User);

        if (quote.IsOwnedBy(callerId))
        {
            context.Succeed(requirement);
        }
        else
        {
            // Pseudonymous ids only (no email or name), so the security log holds no personal data.
            logger.LogWarning(
                DeleteDenied,
                "Caller {CallerId} may not delete quote {QuoteId}: it belongs to {OwnerId}",
                callerId ?? "(no user id)",
                quote.Id,
                quote.OwnerId ?? "(no owner)");
        }

        return Task.CompletedTask;
    }
}
