namespace ProjectionLab;

public class Author
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";

    // A wide column on purpose: a list screen that shows only the author name should never pay for it.
    public string Biography { get; set; } = "";
}
