using Microsoft.AspNetCore.Authorization;
using QuotesApi.Domain;

namespace QuotesApi.Auth;

/// <summary>
/// "The caller created this resource." A rule a claim alone can't answer: it needs the loaded
/// quote or collection, so endpoints check it with
/// IAuthorizationService.AuthorizeAsync(user, resource, policyName).
/// The requirement is only a marker; <see cref="ResourceOwnerAuthorizationHandler"/> does the work.
/// </summary>
public sealed class ResourceOwnerRequirement : IAuthorizationRequirement;

/// <summary>
/// Decides <see cref="ResourceOwnerRequirement"/> for any <see cref="IOwnedResource"/>
/// (Quote, Collection). Registered in DI, so it can take services in its constructor; here a
/// logger, so refused attempts leave a trace.
///
/// It either calls Succeed or does nothing. Doing nothing leaves the requirement unmet, so the
/// policy fails (403). It never calls Fail, which would also veto any other handler that might
/// allow the request (for example a future admin rule).
/// </summary>
public sealed class ResourceOwnerAuthorizationHandler(ILogger<ResourceOwnerAuthorizationHandler> logger)
    : AuthorizationHandler<ResourceOwnerRequirement, IOwnedResource>
{
    public static readonly EventId ChangeDenied = new(4002, "OwnedResourceChangeDenied");

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ResourceOwnerRequirement requirement,
        IOwnedResource resource)
    {
        string? callerId = CallerIdentity.GetOwnerId(context.User);

        if (resource.IsOwnedBy(callerId))
        {
            context.Succeed(requirement);
        }
        else
        {
            // Pseudonymous ids only (no email or name), so the security log holds no personal data.
            // A missing caller or owner id is logged as "(null)" by the logging framework itself.
            logger.LogWarning(
                ChangeDenied,
                "Caller {CallerId} may not change {ResourceType} {ResourceId}: it belongs to {OwnerId}",
                callerId,
                resource.GetType().Name,
                resource.Id,
                resource.OwnerId);
        }

        return Task.CompletedTask;
    }
}
