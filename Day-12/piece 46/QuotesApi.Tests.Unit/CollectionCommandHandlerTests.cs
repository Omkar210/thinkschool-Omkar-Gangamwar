using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using NSubstitute;
using QuotesApi.Commands;
using QuotesApi.Domain;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Time;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// The command handlers, tested WITHOUT HTTP and without a database: repositories, the clock and
/// the authorization service are replaced by NSubstitute fakes. Before the split these rules
/// (not found, not the owner, quote missing) lived inside endpoint lambdas and could only be
/// reached with a real web host and a SQL Server container.
/// </summary>
public class CollectionCommandHandlerTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    private readonly ICollectionRepository _collections = Substitute.For<ICollectionRepository>();
    private readonly IQuoteRepository _quotes = Substitute.For<IQuoteRepository>();
    private readonly IAuthorizationService _authorization = Substitute.For<IAuthorizationService>();
    private readonly IClock _clock = Substitute.For<IClock>();

    public CollectionCommandHandlerTests()
    {
        _clock.UtcNow.Returns(FixedNow);
    }

    // A caller whose token names a local user 7, so CallerIdentity gives "local:7".
    private static ClaimsPrincipal Caller() =>
        new(new ClaimsIdentity([new Claim("sub", "7")], "test"));

    private static ClaimsPrincipal CallerWithoutId() =>
        new(new ClaimsIdentity([], "test"));

    private void OwnerCheckReturns(bool allowed)
    {
        _authorization
            .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(allowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }

    private static Quote ExistingQuote() => Quote.Create("Seneca", "Luck is what happens.", "owner").Quote!;

    // ---- CreateCollectionHandler ----

    [Fact]
    public async Task Create_WithAValidName_SavesACollectionOwnedByTheCaller()
    {
        var handler = new CreateCollectionHandler(_collections);

        CollectionCommandResult result = await handler.HandleAsync(
            new CreateCollectionCommand("Favourites", Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.Done);
        result.Collection!.OwnerId.Should().Be("local:7");
        await _collections.Received(1).AddAsync(result.Collection, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_WhenTheTokenNamesNoUser_IsForbiddenAndSavesNothing()
    {
        var handler = new CreateCollectionHandler(_collections);

        CollectionCommandResult result = await handler.HandleAsync(
            new CreateCollectionCommand("Favourites", CallerWithoutId()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.Forbidden);
        await _collections.DidNotReceive().AddAsync(Arg.Any<Collection>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_WithATooShortName_ThrowsADomainException_AndSavesNothing()
    {
        var handler = new CreateCollectionHandler(_collections);

        Func<Task> act = () => handler.HandleAsync(new CreateCollectionCommand("ab", Caller()), CancellationToken.None);

        await act.Should().ThrowAsync<DomainException>();
        await _collections.DidNotReceive().AddAsync(Arg.Any<Collection>(), Arg.Any<CancellationToken>());
    }

    // ---- AddCollectionItemHandler ----

    private AddCollectionItemHandler AddHandler() => new(_collections, _quotes, _clock, _authorization);

    [Fact]
    public async Task AddItem_WhenTheCollectionDoesNotExist_ReportsNotFound()
    {
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns((Collection?)null);

        CollectionCommandResult result = await AddHandler().HandleAsync(
            new AddCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.CollectionNotFound);
    }

    [Fact]
    public async Task AddItem_WhenTheCallerIsNotTheOwner_IsForbidden_BeforeTheQuoteIsLookedUp()
    {
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns(new Collection("Favourites", "local:9"));
        OwnerCheckReturns(false);

        CollectionCommandResult result = await AddHandler().HandleAsync(
            new AddCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.Forbidden);
        // A non-owner must learn nothing about which quote ids exist.
        await _quotes.DidNotReceive().GetByIdAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _collections.DidNotReceive().UpdateAsync(Arg.Any<Collection>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddItem_WhenTheQuoteDoesNotExist_ReportsQuoteNotFound_AndSavesNothing()
    {
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns(new Collection("Favourites", "local:7"));
        OwnerCheckReturns(true);
        _quotes.GetByIdAsync(5, Arg.Any<CancellationToken>()).Returns((Quote?)null);

        CollectionCommandResult result = await AddHandler().HandleAsync(
            new AddCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.QuoteNotFound);
        await _collections.DidNotReceive().UpdateAsync(Arg.Any<Collection>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddItem_WhenEverythingIsFine_AddsTheQuoteWithTheClockTime_AndSaves()
    {
        var collection = new Collection("Favourites", "local:7");
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns(collection);
        OwnerCheckReturns(true);
        _quotes.GetByIdAsync(5, Arg.Any<CancellationToken>()).Returns(ExistingQuote());

        CollectionCommandResult result = await AddHandler().HandleAsync(
            new AddCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.Done);
        CollectionItem item = collection.Items.Should().ContainSingle().Subject;
        item.QuoteId.Should().Be(5);
        item.AddedAt.Should().Be(FixedNow.UtcDateTime);
        await _collections.Received(1).UpdateAsync(collection, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddItem_ForAQuoteAlreadyInTheCollection_ThrowsADomainException_AndDoesNotSave()
    {
        var collection = new Collection("Favourites", "local:7");
        collection.AddItem(5, FixedNow.UtcDateTime);
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns(collection);
        OwnerCheckReturns(true);
        _quotes.GetByIdAsync(5, Arg.Any<CancellationToken>()).Returns(ExistingQuote());

        Func<Task> act = () => AddHandler().HandleAsync(new AddCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        await act.Should().ThrowAsync<DomainException>();
        await _collections.DidNotReceive().UpdateAsync(Arg.Any<Collection>(), Arg.Any<CancellationToken>());
    }

    // ---- RemoveCollectionItemHandler ----

    private RemoveCollectionItemHandler RemoveHandler() => new(_collections, _authorization);

    [Fact]
    public async Task RemoveItem_WhenTheCollectionDoesNotExist_ReportsNotFound()
    {
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns((Collection?)null);

        CollectionCommandResult result = await RemoveHandler().HandleAsync(
            new RemoveCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.CollectionNotFound);
    }

    [Fact]
    public async Task RemoveItem_WhenTheCallerIsNotTheOwner_IsForbidden_AndSavesNothing()
    {
        var collection = new Collection("Favourites", "local:9");
        collection.AddItem(5, FixedNow.UtcDateTime);
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns(collection);
        OwnerCheckReturns(false);

        CollectionCommandResult result = await RemoveHandler().HandleAsync(
            new RemoveCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.Forbidden);
        collection.Items.Should().HaveCount(1);
        await _collections.DidNotReceive().UpdateAsync(Arg.Any<Collection>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveItem_ForAQuoteNotInTheCollection_ReportsQuoteNotInCollection()
    {
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns(new Collection("Favourites", "local:7"));
        OwnerCheckReturns(true);

        CollectionCommandResult result = await RemoveHandler().HandleAsync(
            new RemoveCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.QuoteNotInCollection);
        await _collections.DidNotReceive().UpdateAsync(Arg.Any<Collection>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveItem_ForAQuoteInTheCollection_RemovesItAndSaves()
    {
        var collection = new Collection("Favourites", "local:7");
        collection.AddItem(5, FixedNow.UtcDateTime);
        _collections.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns(collection);
        OwnerCheckReturns(true);

        CollectionCommandResult result = await RemoveHandler().HandleAsync(
            new RemoveCollectionItemCommand(1, 5, Caller()), CancellationToken.None);

        result.Status.Should().Be(CollectionCommandStatus.Done);
        collection.Items.Should().BeEmpty();
        await _collections.Received(1).UpdateAsync(collection, Arg.Any<CancellationToken>());
    }
}
