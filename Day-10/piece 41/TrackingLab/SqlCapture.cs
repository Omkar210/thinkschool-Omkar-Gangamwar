namespace TrackingLab;

/// <summary>
/// Collects the SQL text of every command EF Core executes. The demos use it to prove which SQL a call produced,
/// for example that SaveChanges updated only the changed column.
/// </summary>
public class SqlCapture
{
    private readonly List<string> commands = new();

    public IReadOnlyList<string> Commands => commands;

    public int Count => commands.Count;

    // EF Core calls this with one log message per executed command.
    public void Record(string message)
    {
        commands.Add(message);
    }

    public void Clear()
    {
        commands.Clear();
    }

    /// <summary>The last executed command whose text contains the given keyword (for example "UPDATE").</summary>
    public string? LastCommandContaining(string keyword)
    {
        for (int i = commands.Count - 1; i >= 0; i--)
        {
            if (commands[i].Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return commands[i];
            }
        }

        return null;
    }
}
