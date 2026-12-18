using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using QuotesApi.Auth;
using QuotesApi.Domain;
using QuotesApi.Models;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// The custom authorization handler, called directly: no web host, no HTTP. The authorization
/// system would build the same AuthorizationHandlerContext from the policy and the resource.
/// </summary>
public class ResourceOwnerAuthorizationHandlerTests
{
    [Fact]
    public async Task HandleAsync_CallerOwnsQuote_Succeeds()
    {
        // Arrange
        var handler = new ResourceOwnerAuthorizationHandler(NullLogger<ResourceOwnerAuthorizationHandler>.Instance);
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "7")], "Bearer"));
        Quote quote = Quote.Create("Seneca", "Text", ownerId: "local:7").Quote!;
        var context = new AuthorizationHandlerContext([new ResourceOwnerRequirement()], caller, quote);

        // Act
        await handler.HandleAsync(context);

        // Assert
        context.HasSucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_CallerOwnsCollection_Succeeds()
    {
        var handler = new ResourceOwnerAuthorizationHandler(NullLogger<ResourceOwnerAuthorizationHandler>.Instance);
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tid", "t1"), new Claim("oid", "o1")], "Bearer"));
        var collection = new Collection("Favourites", "entra:t1:o1");
        var context = new AuthorizationHandlerContext([new ResourceOwnerRequirement()], caller, collection);

        await handler.HandleAsync(context);

        context.HasSucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_CallerIsNotTheOwner_NeitherSucceedsNorFails()
    {
        // Not calling Fail() matters: Fail() would veto any other handler (e.g. a future admin
        // rule) that might still allow the request.
        var handler = new ResourceOwnerAuthorizationHandler(NullLogger<ResourceOwnerAuthorizationHandler>.Instance);
        var intruder = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "8")], "Bearer"));
        Quote quote = Quote.Create("Seneca", "Text", ownerId: "local:7").Quote!;
        var context = new AuthorizationHandlerContext([new ResourceOwnerRequirement()], intruder, quote);

        await handler.HandleAsync(context);

        context.HasSucceeded.Should().BeFalse();
        context.HasFailed.Should().BeFalse();
    }

    [Fact]
    public async Task HandleAsync_CallerIsNotTheOwner_LogsWarning4002()
    {
        ILogger<ResourceOwnerAuthorizationHandler> logger = Substitute.For<ILogger<ResourceOwnerAuthorizationHandler>>();
        var handler = new ResourceOwnerAuthorizationHandler(logger);
        var intruder = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "8")], "Bearer"));
        Quote quote = Quote.Create("Seneca", "Text", ownerId: "local:7").Quote!;
        var context = new AuthorizationHandlerContext([new ResourceOwnerRequirement()], intruder, quote);

        await handler.HandleAsync(context);

        // LogWarning is an extension method; what reaches the logger is one call to Log(...),
        // whose first two arguments are the level and the event id.
        logger.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .Should().ContainSingle()
            .Which.GetArguments().Take(2).Should().Equal(LogLevel.Warning, new EventId(4002, "OwnedResourceChangeDenied"));
    }

    [Fact]
    public async Task HandleAsync_AnonymousCaller_DoesNotSucceed()
    {
        var handler = new ResourceOwnerAuthorizationHandler(NullLogger<ResourceOwnerAuthorizationHandler>.Instance);
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        Quote quote = Quote.Create("Seneca", "Text", ownerId: "local:7").Quote!;
        var context = new AuthorizationHandlerContext([new ResourceOwnerRequirement()], anonymous, quote);

        await handler.HandleAsync(context);

        context.HasSucceeded.Should().BeFalse();
    }

    [Fact]
    public async Task HandleAsync_AnyOwnedResource_AsksTheResourceWithTheCallersOwnerId()
    {
        // NSubstitute stands in for "some owned thing", to check the handler's contract: it
        // builds the caller's owner id and lets the resource decide.
        IOwnedResource resource = Substitute.For<IOwnedResource>();
        resource.IsOwnedBy("local:7").Returns(true);
        var handler = new ResourceOwnerAuthorizationHandler(NullLogger<ResourceOwnerAuthorizationHandler>.Instance);
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "7")], "Bearer"));
        var context = new AuthorizationHandlerContext([new ResourceOwnerRequirement()], caller, resource);

        await handler.HandleAsync(context);

        resource.Received(1).IsOwnedBy("local:7");
        context.HasSucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_ResourceThatIsNotOwned_IsIgnored()
    {
        // The handler only handles IOwnedResource. For anything else it does nothing, so the
        // policy fails closed instead of crashing.
        var handler = new ResourceOwnerAuthorizationHandler(NullLogger<ResourceOwnerAuthorizationHandler>.Instance);
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "7")], "Bearer"));
        var context = new AuthorizationHandlerContext([new ResourceOwnerRequirement()], caller, resource: "not an owned resource");

        await handler.HandleAsync(context);

        context.HasSucceeded.Should().BeFalse();
    }
}
