namespace QuotesApi.Contracts;

/// <summary>One author and every quote they wrote. Response of the deliberately slow perf endpoint.</summary>
public record AuthorWithQuotesResponse(
    string Author,
    IReadOnlyList<QuoteResponse> Quotes
);
