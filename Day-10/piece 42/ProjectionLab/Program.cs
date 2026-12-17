using ProjectionLab;

// Commands (more are added in later phases):
//   seed      drop and recreate the lab database, insert 500 authors and 10,000 quotes
//   count     print the number of rows in each table
//   logging   show how EF Core logs the SQL it sends, with and without sensitive data logging
//   projection  whole-entity query vs Select into a DTO: SQL compared, payload and cost measured (use -c Release)
//   clienteval  accidental client-side evaluation caught from the SQL log, fixed, and measured (use -c Release)

if (args.Length == 0)
{
    Console.WriteLine("Usage: dotnet run -- seed | count | logging | projection | clienteval");
    return 2;
}

switch (args[0])
{
    case "seed":
        await LabDatabase.SeedAsync();
        (int authors, int quotes) = await LabDatabase.CountRowsAsync();
        Console.WriteLine($"Seeded. Authors rows = {authors}, Quotes rows = {quotes}");
        return authors == LabDatabase.AuthorCount && quotes == LabDatabase.QuoteCount ? 0 : 1;

    case "count":
        (int authorRows, int quoteRows) = await LabDatabase.CountRowsAsync();
        Console.WriteLine($"Authors rows = {authorRows}, Quotes rows = {quoteRows}");
        return 0;

    case "logging":
        LoggingDemo();
        Console.WriteLine();
        Console.WriteLine($"Summary: {Checks.Passed} passed, {Checks.Failed} failed");
        return Checks.Failed == 0 ? 0 : 1;

    case "projection":
        ProjectionDemo.Run();
        Console.WriteLine();
        Console.WriteLine($"Summary: {Checks.Passed} passed, {Checks.Failed} failed");
        return Checks.Failed == 0 ? 0 : 1;

    case "clienteval":
        ClientEvaluationDemo.Run();
        Console.WriteLine();
        Console.WriteLine($"Summary: {Checks.Passed} passed, {Checks.Failed} failed");
        return Checks.Failed == 0 ? 0 : 1;

    default:
        Console.WriteLine("Usage: dotnet run -- seed | count | logging | projection | clienteval");
        return 2;
}

static void LoggingDemo()
{
    Checks.Section("Logging the SQL EF Core sends");

    // A variable (not the literal 7) so EF Core sends it as a PARAMETER. That is where sensitive logging matters.
    int ownerId = 7;

    SqlCapture plainLog = new();
    using (LabDbContext context = LabDatabase.CreateContext(plainLog, sensitiveDataLogging: false))
    {
        context.Quotes.Where(q => q.OwnerId == ownerId).Select(q => q.Id).Take(3).ToList();
    }

    SqlCapture sensitiveLog = new();
    using (LabDbContext context = LabDatabase.CreateContext(sensitiveLog, sensitiveDataLogging: true))
    {
        context.Quotes.Where(q => q.OwnerId == ownerId).Select(q => q.Id).Take(3).ToList();
    }

    Console.WriteLine();
    Console.WriteLine("  SQL text (same in both runs):");
    Console.WriteLine($"    {plainLog.SqlOnly(0)}");
    Console.WriteLine();
    Console.WriteLine("  Executed line, default logging:");
    Console.WriteLine($"    {plainLog.ExecutedLine(0)}");
    Console.WriteLine("  Executed line, EnableSensitiveDataLogging:");
    Console.WriteLine($"    {sensitiveLog.ExecutedLine(0)}");
    Console.WriteLine();

    Checks.Check(
        "one query logged exactly one SQL command in each run",
        plainLog.Count == 1 && sensitiveLog.Count == 1,
        $"commands logged: {plainLog.Count} and {sensitiveLog.Count}");

    Checks.Check(
        "SQL text is identical with and without sensitive logging",
        plainLog.SqlOnly(0) == sensitiveLog.SqlOnly(0),
        "only the parameter display differs");

    Checks.Check(
        "default logging hides parameter values",
        plainLog.ExecutedLine(0).Contains("='?'") && !plainLog.ExecutedLine(0).Contains("='7'"),
        "parameters are shown as '?'");

    Checks.Check(
        "EnableSensitiveDataLogging shows the parameter value 7",
        sensitiveLog.ExecutedLine(0).Contains("='7'"),
        "this is why it must stay a development-only switch");
}
