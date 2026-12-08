namespace QuotesApi.Contracts;

public record QuoteResponse(
    int Id,
    string Author,
    string Text
);
