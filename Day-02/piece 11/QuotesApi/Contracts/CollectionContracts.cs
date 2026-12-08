namespace QuotesApi.Contracts;

public record CreateCollectionRequest(
    string? Name,
    string? OwnerId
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
