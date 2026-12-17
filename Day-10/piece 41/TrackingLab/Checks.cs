namespace TrackingLab;

/// <summary>
/// A tiny pass/fail recorder. Each demo states a claim ("a tracked query returns the same object twice"),
/// then checks it against what EF Core actually did. The program exits with a non-zero code if any claim fails,
/// so the lab proves its own statements instead of just printing them.
/// </summary>
public static class Checks
{
    private static int passed;
    private static int failed;

    public static int Passed => passed;

    public static int Failed => failed;

    public static void Check(string claim, bool isTrue, string detail)
    {
        if (isTrue)
        {
            passed++;
            Console.WriteLine($"  PASS  {claim}");
        }
        else
        {
            failed++;
            Console.WriteLine($"  FAIL  {claim}");
        }

        Console.WriteLine($"        {detail}");
    }

    public static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
    }
}
