using QuotesApi.Domain;

namespace QuotesApi.Commands;

/// <summary>
/// How a command ended, without any HTTP in it. The endpoint turns each status into a status code.
/// Broken DOMAIN rules (name too short, duplicate quote, collection full) are not here: the
/// aggregate throws DomainException and the exception middleware answers 400, as before.
/// </summary>
public enum CollectionCommandStatus
{
    Done,
    CollectionNotFound,
    Forbidden,
    QuoteNotFound,
    QuoteNotInCollection
}

/// <summary>The status, plus the changed collection when the status is Done.</summary>
public sealed record CollectionCommandResult(CollectionCommandStatus Status, Collection? Collection)
{
    public static CollectionCommandResult Done(Collection collection) =>
        new(CollectionCommandStatus.Done, collection);

    public static CollectionCommandResult Failed(CollectionCommandStatus status) =>
        new(status, null);
}
