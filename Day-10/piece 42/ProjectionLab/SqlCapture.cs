namespace ProjectionLab;

/// <summary>
/// Collects the commands EF Core executes. EF Core's log message for one command has three kinds of lines:
///   info: ...                      the log header (level, time, event id)
///   Executed DbCommand (36ms) [Parameters=[...], ...]   duration and parameters
///   SELECT ...                     the SQL itself
/// Only the SQL lines are stable between runs, so comparisons must use <see cref="SqlOnly"/>.
/// </summary>
public class SqlCapture
{
    private readonly List<string> _messages = new();

    public IReadOnlyList<string> Messages => _messages;
    public int Count => _messages.Count;

    public void Record(string message)
    {
        _messages.Add(message);
    }

    public void Clear()
    {
        _messages.Clear();
    }

    /// <summary>The SQL text of the n-th captured command, without the header and the duration line.</summary>
    public string SqlOnly(int index)
    {
        IEnumerable<string> sqlLines = _messages[index]
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0
                && !line.StartsWith("info:", StringComparison.OrdinalIgnoreCase)
                && !line.Contains("Executed DbCommand", StringComparison.Ordinal));

        return string.Join(' ', sqlLines);
    }

    /// <summary>The "Executed DbCommand (..ms) [Parameters=[...]...]" line of the n-th captured command.</summary>
    public string ExecutedLine(int index)
    {
        return _messages[index]
            .Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.Contains("Executed DbCommand", StringComparison.Ordinal)) ?? "";
    }
}
