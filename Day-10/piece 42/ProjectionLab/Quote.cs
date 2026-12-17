namespace ProjectionLab;

public class Quote
{
    public int Id { get; set; }
    public string Text { get; set; } = "";

    // A second wide column the list screen never needs.
    public string Notes { get; set; } = "";

    public int AuthorId { get; set; }

    // Navigation property: EF Core fills it when you Include(q => q.Author) or when a query projects through it.
    public Author Author { get; set; } = null!;

    public int OwnerId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
}
