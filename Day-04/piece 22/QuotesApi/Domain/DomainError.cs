namespace QuotesApi.Domain;

/// <summary>
/// One broken rule, returned (not thrown) by a factory such as <c>Quote.Create</c>.
/// <see cref="Field"/> names the input to fix, matching the JSON property name.
/// </summary>
public sealed record DomainError(string Field, string Message);
