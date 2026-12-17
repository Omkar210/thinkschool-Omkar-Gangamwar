using TrackingLab;

// Usage: dotnet run -- <command>
//   seed    drop and recreate the scratch database and insert 10,000 rows
//   count   print how many rows the Quotes table holds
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

    default:
        Console.WriteLine("Usage: dotnet run -- seed | count");
        return 2;
}
