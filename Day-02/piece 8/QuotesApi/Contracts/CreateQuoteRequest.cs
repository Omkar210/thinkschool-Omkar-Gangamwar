namespace QuotesApi.Contracts;

public record CreateQuoteRequest(
    string? Author,
    string? Text
);