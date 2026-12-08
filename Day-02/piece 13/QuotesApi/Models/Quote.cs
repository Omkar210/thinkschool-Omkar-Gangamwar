using QuotesApi.Domain;

namespace QuotesApi.Models;

/// <summary>
/// A published quote. The only way to get a new one is <see cref="Create"/>, which checks the
/// rules first, so every Quote in memory or in the database is valid:
///   - Author is 1-200 characters after trimming.
///   - Text is 1-1000 characters after trimming.
///   - Author and Text never change after creation (get-only: not even this class can set them).
///   - A quote is never removed, only soft-deleted with <see cref="Delete"/>.
/// </summary>
public sealed class Quote
{
    public const int AuthorMaxLength = 200;
    public const int TextMaxLength = 1000;

    // Used by EF Core when loading from the database. Private so application code cannot
    // create a Quote that skipped the rules.
    private Quote()
    {
        Author = string.Empty;
        Text = string.Empty;
    }

    private Quote(string author, string text)
    {
        Author = author;
        Text = text;
    }

    public int Id { get; private set; }
    public string Author { get; }
    public string Text { get; }
    public bool IsDeleted { get; private set; }

    /// <summary>
    /// Returns a valid quote, or every rule the input breaks. Bad input is expected here (it
    /// comes from users), so it is a return value, not an exception.
    /// </summary>
    public static QuoteCreationResult Create(string? author, string? text)
    {
        string trimmedAuthor = author?.Trim() ?? string.Empty;
        string trimmedText = text?.Trim() ?? string.Empty;
        var errors = new List<DomainError>();

        if (trimmedAuthor.Length == 0)
            errors.Add(new DomainError("author", "Author is required."));
        else if (trimmedAuthor.Length > AuthorMaxLength)
            errors.Add(new DomainError("author", $"Author must not exceed {AuthorMaxLength} characters."));

        if (trimmedText.Length == 0)
            errors.Add(new DomainError("text", "Quote text is required."));
        else if (trimmedText.Length > TextMaxLength)
            errors.Add(new DomainError("text", $"Quote text must not exceed {TextMaxLength} characters."));

        if (errors.Count > 0)
            return QuoteCreationResult.Failure(errors);

        return QuoteCreationResult.Success(new Quote(trimmedAuthor, trimmedText));
    }

    /// <summary>Hides the quote from the API. The row stays, so collections never point at nothing.</summary>
    public void Delete()
    {
        IsDeleted = true;
    }
}

/// <summary>Either a valid <see cref="Quote"/> or the list of rules the input broke, never both.</summary>
public sealed class QuoteCreationResult
{
    private QuoteCreationResult(Quote? quote, IReadOnlyList<DomainError> errors)
    {
        Quote = quote;
        Errors = errors;
    }

    public Quote? Quote { get; }
    public IReadOnlyList<DomainError> Errors { get; }
    public bool Succeeded => Quote is not null;

    public static QuoteCreationResult Success(Quote quote) => new(quote, []);

    public static QuoteCreationResult Failure(IReadOnlyList<DomainError> errors) => new(null, errors);
}
