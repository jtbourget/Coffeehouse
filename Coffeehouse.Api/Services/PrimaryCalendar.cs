using System.Text.Json;

namespace Coffeehouse.Api.Services;

/// <summary>One state's primary: which federal races are on it and whether all parties share one ballot.</summary>
public record PrimaryElection(string State, string Name, DateTime Date, bool Presidential, bool Congressional, bool AllPartiesTogether = false);

/// <summary>
/// The 2028 primary dates in BallotData/Primaries.json, each listed with its source. Dates that are not settled are left out.
/// </summary>
public static class PrimaryCalendar
{
    private static readonly string[] Parties = { "Democratic", "Republican" };

    private static readonly Lazy<List<PrimaryElection>> All = new(() =>
    {
        using var stream = typeof(PrimaryCalendar).Assembly.GetManifestResourceStream("Primaries.json")!;
        return JsonSerializer.Deserialize<List<PrimaryElection>>(stream, JsonSerializerOptions.Web)!;
    });

    /// <summary>Returns the state's primaries that haven't happened yet.</summary>
    public static IEnumerable<PrimaryElection> Upcoming(string state) =>
        All.Value.Where(p => p.State == state && p.Date >= DateTime.Today);

    /// <summary>Returns the state's listed primaries, past ones included.</summary>
    public static IEnumerable<PrimaryElection> ForState(string state) => All.Value.Where(p => p.State == state);

    /// <summary>Returns true if the state has a listed primary on that day.</summary>
    public static bool Includes(string? state, DateTime date) => All.Value.Any(p => p.State == state && p.Date == date);

    /// <summary>Splits a race into one per party, or keeps it whole where all parties share a ballot.</summary>
    public static IEnumerable<(string Office, Func<string, bool> Includes)> Ballots(PrimaryElection primary, string office)
    {
        // Presidential primaries are always run by party.
        if (primary.AllPartiesTogether && office != FederalRaceService.President) return new[] { (OfficeName(office, null), (Func<string, bool>)(_ => true)) };
        return Parties.Select(party => (OfficeName(office, party), (Func<string, bool>)(p => PartyName(p) == party)));
    }

    /// <summary>Name of a race on a primary ballot. Every source uses it, so they update the same race.</summary>
    public static string OfficeName(string office, string? party) =>
        string.IsNullOrWhiteSpace(party) ? $"{office} (primary)" : $"{office} ({PartyName(party)} primary)";

    /// <summary>Gives the major parties one spelling; state affiliates such as Minnesota's DFL count as Democratic.</summary>
    public static string PartyName(string party)
    {
        var name = party.Trim();
        if (name.StartsWith("Democrat", StringComparison.OrdinalIgnoreCase) || name.ToUpperInvariant() is "DEM" or "DFL" or "D") return "Democratic";
        if (name.StartsWith("Republican", StringComparison.OrdinalIgnoreCase) || name.ToUpperInvariant() is "REP" or "GOP" or "R") return "Republican";
        return name;
    }
}
