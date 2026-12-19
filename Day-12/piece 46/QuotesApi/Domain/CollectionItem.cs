namespace QuotesApi.Domain;

/// <summary>
/// Value object: "this quote was added at this time". It has no identity of its own, so two
/// items with the same QuoteId and AddedAt are equal (a record compares by value).
/// It is immutable: get-only properties, no setters, and `with` cannot change them.
/// </summary>
public sealed record CollectionItem
{
    public CollectionItem(int quoteId, DateTime addedAt)
    {
        if (quoteId <= 0)
        {
            throw new DomainException("quoteId", "QuoteId must be a positive number.");
        }

        QuoteId = quoteId;
        AddedAt = addedAt;
    }

    public int QuoteId { get; }

    /// <summary>UTC time the quote was added to the collection.</summary>
    public DateTime AddedAt { get; }
}
