using Microsoft.AspNetCore.Authorization;
using QuotesApi.Auth;
using QuotesApi.Repositories;

namespace QuotesApi.Commands;

/// <summary>Handles <see cref="RemoveCollectionItemCommand"/>.</summary>
public sealed class RemoveCollectionItemHandler
{
    private readonly ICollectionRepository _collections;
    private readonly IAuthorizationService _authorization;

    public RemoveCollectionItemHandler(ICollectionRepository collections, IAuthorizationService authorization)
    {
        _collections = collections;
        _authorization = authorization;
    }

    public async Task<CollectionCommandResult> HandleAsync(RemoveCollectionItemCommand command, CancellationToken ct)
    {
        var collection = await _collections.GetByIdAsync(command.CollectionId, ct);

        if (collection is null)
            return CollectionCommandResult.Failed(CollectionCommandStatus.CollectionNotFound);

        AuthorizationResult allowed = await _authorization.AuthorizeAsync(
            command.Caller, collection, QuotePolicies.CanChangeOwnCollection);
        if (!allowed.Succeeded)
            return CollectionCommandResult.Failed(CollectionCommandStatus.Forbidden);

        // The aggregate throws (-> 400) if asked to remove a quote it does not hold. For HTTP,
        // that case is "not found", so the handler checks first and reports it as a status.
        if (!collection.ContainsQuote(command.QuoteId))
            return CollectionCommandResult.Failed(CollectionCommandStatus.QuoteNotInCollection);

        collection.RemoveItem(command.QuoteId);

        await _collections.UpdateAsync(collection, ct);

        return CollectionCommandResult.Done(collection);
    }
}
