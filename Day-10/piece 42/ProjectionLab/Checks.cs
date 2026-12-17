namespace ProjectionLab;

/// <summary>
/// Tiny pass/fail recorder. Every claim the lab makes is a Check, so the console output is evidence,
/// and the program exits with code 1 if any claim is false.
/// </summary>
public static class Checks
{
    public static int Passed { get; private set; }
    public static int Failed { get; private set; }

    public static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
    }

    public static void Check(string claim, bool isTrue, string detail)
    {
        if (isTrue)
        {
            Passed++;
        }
        else
        {
            Failed++;
        }

        Console.WriteLine($"  {(isTrue ? "PASS" : "FAIL")}  {claim}");
        Console.WriteLine($"        {detail}");
    }
}
