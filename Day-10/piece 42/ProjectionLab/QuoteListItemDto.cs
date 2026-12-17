namespace ProjectionLab;

/// <summary>
/// What a "list of quotes" screen actually shows: four values.
/// A DTO (data transfer object) is a plain class that carries only the data one use case needs.
/// </summary>
public class QuoteListItemDto
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
    public string AuthorName { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
}
