using TrackingLab;

// Usage: dotnet run -- <command>
//   seed    drop and recreate the scratch database and insert 10,000 rows
//   count     print how many rows the Quotes table holds
//   tracking  identity resolution and tracked vs not tracked demos (exit code 1 if any check fails)
// Later phases add more commands.

string command = args.Length > 0 ? args[0].ToLowerInvariant() : string.Empty;

switch (command)
{
    case "seed":
        await LabDatabase.SeedAsync();
        int seeded = await LabDatabase.CountRowsAsync();
        Console.WriteLine($"Seeded. Quotes rows = {seeded}");
        return seeded == LabDatabase.SeedRowCount ? 0 : 1;

    case "count":
        Console.WriteLine($"Quotes rows = {await LabDatabase.CountRowsAsync()}");
        return 0;

    case "tracking":
        await IdentityResolutionDemo.RunAsync();
        await TrackedVsNotTrackedDemo.RunAsync();

        Console.WriteLine();
        Console.WriteLine($"Summary: {Checks.Passed} passed, {Checks.Failed} failed");
        return Checks.Failed == 0 ? 0 : 1;

    default:
        Console.WriteLine("Usage: dotnet run -- seed | count | tracking");
        return 2;
}
