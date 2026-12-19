using QuotesApi.Auth;
using QuotesApi.Domain;
using QuotesApi.Repositories;

namespace QuotesApi.Commands;

/// <summary>Handles <see cref="CreateCollectionCommand"/>: validate (in the aggregate), then save.</summary>
public sealed class CreateCollectionHandler
{
    private readonly ICollectionRepository _collections;

    public CreateCollectionHandler(ICollectionRepository collections)
    {
        _collections = collections;
    }

    public async Task<CollectionCommandResult> HandleAsync(CreateCollectionCommand command, CancellationToken ct)
    {
        // The owner is whoever's token this is. It used to come from the request body, which
        // let anyone create collections in someone else's name.
        string? ownerId = CallerIdentity.GetOwnerId(command.Caller);
        if (ownerId is null)
            return CollectionCommandResult.Failed(CollectionCommandStatus.Forbidden); // a token that names no user can't own anything

        // The constructor validates the name; invalid input throws DomainException (400).
        var collection = new Collection(command.Name ?? string.Empty, ownerId);

        await _collections.AddAsync(collection, ct);

        return CollectionCommandResult.Done(collection);
    }
}
