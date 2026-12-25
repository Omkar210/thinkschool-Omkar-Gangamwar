namespace QuotesApi.Contracts;

/// <summary>
/// The answer to GET /api/quotes/batch: the quotes that were found, in the order their ids were
/// asked for, and the ids that were not found (unknown, or soft-deleted).
/// </summary>
public record QuoteBatchResponse(
    IReadOnlyList<QuoteResponse> Items,
    IReadOnlyList<int> MissingIds
);
