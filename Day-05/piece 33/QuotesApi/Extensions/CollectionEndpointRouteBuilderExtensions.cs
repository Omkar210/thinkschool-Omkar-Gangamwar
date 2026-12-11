using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Domain;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Time;

namespace QuotesApi.Extensions;

/// <summary>
/// Endpoints for the Collection aggregate. Each mutation follows the same three steps:
/// load the aggregate, call ONE method on it (which enforces the rules or throws
/// DomainException -> 400), save it. Endpoints never touch the item list directly.
/// </summary>
public static class CollectionEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapCollectionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/collections");

        group.MapPost("/", async (
            ICollectionRepository collections,
            CreateCollectionRequest request,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            // The owner is whoever's token this is. It used to come from the request body,
            // which let anyone create collections in someone else's name.
            string? ownerId = CallerIdentity.GetOwnerId(user);
            if (ownerId is null)
                return Results.Forbid(); // a token that names no user can't own anything

            // The constructor validates the name; invalid input throws DomainException (400).
            var collection = new Collection(request.Name ?? string.Empty, ownerId);

            await collections.AddAsync(collection, ct);

            return Results.Created($"/api/collections/{collection.Id}", ToResponse(collection));
        })
        .RequireAuthorization(QuotePolicies.CanEditCollections);

        group.MapGet("/{id:int}", async (
            ICollectionRepository collections,
            int id,
            CancellationToken ct) =>
        {
            var collection = await collections.GetByIdAsync(id, ct);

            if (collection is null)
                return CollectionNotFound(id);

            return Results.Ok(ToResponse(collection));
        });

        // The quotes of a collection, with their text. A collection stores only quote ids (quotes
        // are a separate aggregate), so the text has to be looked up.
        group.MapGet("/{id:int}/quotes", async (
            ICollectionRepository collections,
            IQuoteRepository quotes,
            int id,
            CancellationToken ct) =>
        {
            var collection = await collections.GetByIdAsync(id, ct);

            if (collection is null)
                return CollectionNotFound(id);

            // One query for all the quotes (it was one query per item: the N+1 problem). The
            // database returns them in any order, so they are put back in the order they were
            // added to the collection. An id whose quote is gone (soft-deleted) is skipped.
            List<int> quoteIds = collection.Items.Select(item => item.QuoteId).ToList();
            IReadOnlyList<Quote> loaded = await quotes.GetByIdsAsync(quoteIds, ct);
            Dictionary<int, Quote> byId = loaded.ToDictionary(quote => quote.Id);

            var found = new List<QuoteResponse>();
            foreach (int quoteId in quoteIds)
            {
                if (byId.TryGetValue(quoteId, out Quote? quote))
                    found.Add(new QuoteResponse(quote.Id, quote.Author, quote.Text));
            }

            return Results.Ok(new CollectionQuotesResponse(collection.Id, collection.Name, found));
        });

        group.MapPost("/{id:int}/items", async (
            ICollectionRepository collections,
            IQuoteRepository quotes,
            IClock clock,
            IAuthorizationService authorization,
            ClaimsPrincipal user,
            int id,
            AddCollectionItemRequest request,
            CancellationToken ct) =>
        {
            var collection = await collections.GetByIdAsync(id, ct);

            if (collection is null)
                return CollectionNotFound(id);

            // Only the collection's owner may change its items. Checked before looking at the
            // request, so a non-owner learns nothing about which quote ids exist.
            if (!(await authorization.AuthorizeAsync(user, collection, QuotePolicies.CanChangeOwnCollection)).Succeeded)
                return Results.Forbid();

            // A quote is a separate aggregate: the collection only stores its id, so checking
            // that the quote exists is the endpoint's job. Non-positive ids skip the lookup and
            // are rejected by the aggregate itself with a 400.
            if (request.QuoteId > 0 && await quotes.GetByIdAsync(request.QuoteId, ct) is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Quote not found",
                    detail: $"Quote {request.QuoteId} does not exist.");
            }

            // The time comes from the injected clock, not DateTime.UtcNow, so tests can fix it.
            // The domain stores a UTC DateTime, hence .UtcDateTime.
            collection.AddItem(request.QuoteId, clock.UtcNow.UtcDateTime); // throws DomainException if a rule breaks

            await collections.UpdateAsync(collection, ct);

            return Results.Ok(ToResponse(collection));
        })
        .RequireAuthorization(QuotePolicies.CanEditCollections);

        group.MapDelete("/{id:int}/items/{quoteId:int}", async (
            ICollectionRepository collections,
            IAuthorizationService authorization,
            ClaimsPrincipal user,
            int id,
            int quoteId,
            CancellationToken ct) =>
        {
            var collection = await collections.GetByIdAsync(id, ct);

            if (collection is null)
                return CollectionNotFound(id);

            if (!(await authorization.AuthorizeAsync(user, collection, QuotePolicies.CanChangeOwnCollection)).Succeeded)
                return Results.Forbid();

            // The aggregate throws (-> 400) if asked to remove a quote it does not hold. For HTTP,
            // that case is "not found", so check first and answer 404.
            if (!collection.ContainsQuote(quoteId))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Quote not in collection",
                    detail: $"Quote {quoteId} is not in collection {id}.");
            }

            collection.RemoveItem(quoteId);

            await collections.UpdateAsync(collection, ct);

            return Results.NoContent();
        })
        .RequireAuthorization(QuotePolicies.CanEditCollections);

        return app;
    }

    private static IResult CollectionNotFound(int id)
    {
        return Results.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Collection not found",
            detail: $"Collection {id} does not exist.");
    }

    private static CollectionResponse ToResponse(Collection collection)
    {
        var items = collection.Items
            .Select(item => new CollectionItemResponse(item.QuoteId, item.AddedAt))
            .ToList();

        return new CollectionResponse(collection.Id, collection.Name, collection.OwnerId, items);
    }
}
