namespace TrackingLab;

/// <summary>
/// A plain entity shaped like the Quotes API's Quote: a few columns of realistic width.
/// It is a normal class with settable properties. That matters: EF Core tracks changes by taking a
/// snapshot of each property when the entity is loaded and comparing it later (snapshot change tracking).
/// </summary>
public class Quote
{
    public int Id { get; set; }

    // "= string.Empty" keeps the compiler's nullable checks happy: EF Core fills these when it reads a row.
    public string Text { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public int OwnerId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public bool IsDeleted { get; set; }
}
