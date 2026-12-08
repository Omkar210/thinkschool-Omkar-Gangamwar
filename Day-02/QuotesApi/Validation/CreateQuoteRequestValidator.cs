using QuotesApi.Contracts;

namespace QuotesApi.Validation;

/// <summary>
/// Validates the body of POST /api/quotes. Moved out of the endpoint unchanged (same rules,
/// same messages, same order).
///
/// Registered as Transient: a new instance each time it is resolved. It is cheap to create
/// and keeps no data between calls, so a fresh one per use is the simplest safe choice.
/// </summary>
public sealed class CreateQuoteRequestValidator
{
    public const int AuthorMaxLength = 100;
    public const int TextMaxLength = 2000;

    /// <summary>Returns field -> messages. An empty dictionary means the request is valid.</summary>
    public Dictionary<string, string[]> Validate(CreateQuoteRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Author))
            errors["author"] = ["Author is required."];
        else if (request.Author.Length > AuthorMaxLength)
            errors["author"] = [$"Author must not exceed {AuthorMaxLength} characters."];

        if (string.IsNullOrWhiteSpace(request.Text))
            errors["text"] = ["Quote text is required."];
        else if (request.Text.Length > TextMaxLength)
            errors["text"] = [$"Quote text must not exceed {TextMaxLength} characters."];

        return errors;
    }
}
