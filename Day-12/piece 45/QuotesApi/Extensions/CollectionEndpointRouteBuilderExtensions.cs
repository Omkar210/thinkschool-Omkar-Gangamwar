using System.Security.Claims;
using QuotesApi.Auth;
using QuotesApi.Commands;
using QuotesApi.Contracts;
using QuotesApi.Domain;
using QuotesApi.Models;
using QuotesApi.Repositories;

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

        // WRITE side: each endpoint builds a command, hands it to its handler, and turns the
        // handler's status into an HTTP answer. The rules live in the handler and the aggregate.
        group.MapPost("/", async (
            CreateCollectionHandler handler,
            CreateCollectionRequest request,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            CollectionCommandResult result = await handler.HandleAsync(
                new CreateCollectionCommand(request.Name, user), ct);

            if (result.Status == CollectionCommandStatus.Forbidden)
                return Results.Forbid();

            Collection collection = result.Collection!;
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
            AddCollectionItemHandler handler,
            ClaimsPrincipal user,
            int id,
            AddCollectionItemRequest request,
            CancellationToken ct) =>
        {
            CollectionCommandResult result = await handler.HandleAsync(
                new AddCollectionItemCommand(id, request.QuoteId, user), ct);

            return result.Status switch
            {
                CollectionCommandStatus.CollectionNotFound => CollectionNotFound(id),
                CollectionCommandStatus.Forbidden => Results.Forbid(),
                CollectionCommandStatus.QuoteNotFound => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Quote not found",
                    detail: $"Quote {request.QuoteId} does not exist."),
                _ => Results.Ok(ToResponse(result.Collection!))
            };
        })
        .RequireAuthorization(QuotePolicies.CanEditCollections);

        group.MapDelete("/{id:int}/items/{quoteId:int}", async (
            RemoveCollectionItemHandler handler,
            ClaimsPrincipal user,
            int id,
            int quoteId,
            CancellationToken ct) =>
        {
            CollectionCommandResult result = await handler.HandleAsync(
                new RemoveCollectionItemCommand(id, quoteId, user), ct);

            return result.Status switch
            {
                CollectionCommandStatus.CollectionNotFound => CollectionNotFound(id),
                CollectionCommandStatus.Forbidden => Results.Forbid(),
                CollectionCommandStatus.QuoteNotInCollection => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Quote not in collection",
                    detail: $"Quote {quoteId} is not in collection {id}."),
                _ => Results.NoContent()
            };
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
