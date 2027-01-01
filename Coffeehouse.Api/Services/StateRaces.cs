using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Names and areas for races elected by the whole state or by a state legislative district, so that every state's importer
/// stores them the same way. Their areas are the OCD IDs Geocodio gives for the voter's state and districts.
/// </summary>
public static class StateRaces
{
    /// <summary>States whose lower chamber isn't called the House of Representatives.</summary>
    private static readonly Dictionary<string, string> LowerChambers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CA"] = "State Assembly", ["NV"] = "State Assembly", ["NY"] = "State Assembly", ["WI"] = "State Assembly",
        ["NJ"] = "General Assembly", ["MD"] = "House of Delegates", ["VA"] = "House of Delegates", ["WV"] = "House of Delegates"
    };

    /// <summary>The state's full name, such as "Virginia" for "VA".</summary>
    public static string StateName(string state) =>
        StateHelper.StateNameToCode.First(p => p.Value.Equals(state, StringComparison.OrdinalIgnoreCase) && p.Key.Length > 2).Key;

    /// <summary>An office elected by the whole state: "Governor" becomes "Virginia Governor".</summary>
    public static (string Office, string Area) Statewide(string state, string office) =>
        ($"{StateName(state)} {office}", StateHelper.DivisionId(state));

    /// <summary>A seat in the state senate: "Virginia State Senate, District 9".</summary>
    public static (string Office, string Area)? Senate(string state, string district) =>
        District(district) is { } number
            ? ($"{StateName(state)} State Senate, District {number.ToUpperInvariant()}", $"{StateHelper.DivisionId(state)}/sldu:{number}")
            : null;

    /// <summary>A seat in the lower chamber: "Virginia House of Delegates, District 48", or "Minnesota House of Representatives, District 10A".</summary>
    public static (string Office, string Area)? House(string state, string district) =>
        District(district) is { } number
            ? ($"{StateName(state)} {LowerChambers.GetValueOrDefault(state, "House of Representatives")}, District {number.ToUpperInvariant()}",
                $"{StateHelper.DivisionId(state)}/sldl:{number}")
            : null;

    /// <summary>"048", "District 48" or "10A" become "48" and "10a", as in Geocodio's OCD IDs; null if there is no number.</summary>
    private static string? District(string district)
    {
        var match = Regex.Match(district, @"(\d+)\s*([A-Za-z])?\b");
        return match.Success ? int.Parse(match.Groups[1].Value) + match.Groups[2].Value.ToLowerInvariant() : null;
    }
}
