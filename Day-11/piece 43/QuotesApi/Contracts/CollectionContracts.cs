namespace QuotesApi.Contracts;

// No OwnerId: the owner is taken from the caller's token. Old clients that still send
// "ownerId" are not broken; System.Text.Json ignores properties the record doesn't have.
public record CreateCollectionRequest(
    string? Name
);

public record AddCollectionItemRequest(
    int QuoteId
);

public record CollectionResponse(
    int Id,
    string Name,
    string OwnerId,
    IReadOnlyList<CollectionItemResponse> Items
);

public record CollectionItemResponse(
    int QuoteId,
    DateTime AddedAt
);

/// <summary>A collection with the full quotes in it (CollectionResponse has only their ids).</summary>
public record CollectionQuotesResponse(
    int Id,
    string Name,
    IReadOnlyList<QuoteResponse> Quotes
);
