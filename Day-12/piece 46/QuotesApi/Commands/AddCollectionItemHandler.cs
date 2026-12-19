using Microsoft.AspNetCore.Authorization;
using QuotesApi.Auth;
using QuotesApi.Repositories;
using QuotesApi.Time;

namespace QuotesApi.Commands;

/// <summary>
/// Handles <see cref="AddCollectionItemCommand"/>. Same steps as the endpoint had before, in the
/// same order: find the collection, check the owner, check the quote exists, call ONE aggregate
/// method, save.
/// </summary>
public sealed class AddCollectionItemHandler
{
    private readonly ICollectionRepository _collections;
    private readonly IQuoteRepository _quotes;
    private readonly IClock _clock;
    private readonly IAuthorizationService _authorization;

    public AddCollectionItemHandler(
        ICollectionRepository collections,
        IQuoteRepository quotes,
        IClock clock,
        IAuthorizationService authorization)
    {
        _collections = collections;
        _quotes = quotes;
        _clock = clock;
        _authorization = authorization;
    }

    public async Task<CollectionCommandResult> HandleAsync(AddCollectionItemCommand command, CancellationToken ct)
    {
        var collection = await _collections.GetByIdAsync(command.CollectionId, ct);

        if (collection is null)
            return CollectionCommandResult.Failed(CollectionCommandStatus.CollectionNotFound);

        // Only the collection's owner may change its items. Checked before looking at the
        // quote id, so a non-owner learns nothing about which quote ids exist.
        AuthorizationResult allowed = await _authorization.AuthorizeAsync(
            command.Caller, collection, QuotePolicies.CanChangeOwnCollection);
        if (!allowed.Succeeded)
            return CollectionCommandResult.Failed(CollectionCommandStatus.Forbidden);

        // A quote is a separate aggregate: the collection only stores its id, so checking that
        // the quote exists is the handler's job. Non-positive ids skip the lookup and are
        // rejected by the aggregate itself with a 400.
        if (command.QuoteId > 0 && await _quotes.GetByIdAsync(command.QuoteId, ct) is null)
            return CollectionCommandResult.Failed(CollectionCommandStatus.QuoteNotFound);

        // The time comes from the injected clock, not DateTime.UtcNow, so tests can fix it.
        // The domain stores a UTC DateTime, hence .UtcDateTime.
        collection.AddItem(command.QuoteId, _clock.UtcNow.UtcDateTime); // throws DomainException if a rule breaks

        await _collections.UpdateAsync(collection, ct);

        return CollectionCommandResult.Done(collection);
    }
}
