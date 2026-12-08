namespace QuotesApi.Domain;

/// <summary>
/// Thrown by an aggregate when an operation would break one of its rules (invariants).
/// The API turns it into a 400 ValidationProblemDetails; <see cref="Field"/> names the
/// offending input so the client knows what to fix.
/// </summary>
public sealed class DomainException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
