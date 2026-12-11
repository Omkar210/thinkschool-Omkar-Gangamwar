namespace QuotesApi.Contracts;

public record QuotePageResponse(
    int Page,
    int Size,
    int TotalCount,
    IReadOnlyList<QuoteResponse> Items
);
