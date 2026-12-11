namespace QuotesApi.Contracts;

/// <summary>
/// The paging rules for GET /api/quotes?page=&amp;size=. Moved out of the endpoint so every
/// branch can be unit-tested; the endpoint turns the errors into a 400 ValidationProblem.
/// </summary>
public static class PageQuery
{
    public const int MinPage = 1;
    public const int MinSize = 1;

    /// <summary>
    /// maxSize comes from configuration (QuotesOptions.MaxPageSize), so it can change while the app runs.
    /// Null when page and size are valid. Otherwise the errors for a ValidationProblem, in the
    /// same shape the endpoint has always returned: both keys present, an empty array for the
    /// field that is fine.
    /// </summary>
    public static Dictionary<string, string[]>? Validate(int page, int size, int maxSize)
    {
        bool pageValid = page >= MinPage;
        bool sizeValid = size >= MinSize && size <= maxSize;

        if (pageValid && sizeValid)
            return null;

        return new Dictionary<string, string[]>
        {
            ["page"] = pageValid ? [] : ["Page must be at least 1."],
            ["size"] = sizeValid ? [] : [$"Size must be between {MinSize} and {maxSize}."]
        };
    }
}
