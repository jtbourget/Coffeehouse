using System.Text.Json;

namespace Coffeehouse.Api.Services;

/// <summary>
/// IDs for local areas such as cities and school districts. They start with the state's code ("mn:city:43000") and use
/// the state's own numbers, so a voter is matched to a race by code and never by name.
/// </summary>
public static class LocalAreas
{
    private static readonly Lazy<Dictionary<string, string>> WisconsinSchools = new(() => ReadCodes("WisconsinSchoolDistricts.json"));

    public static bool IsLocal(string? areaId) => areaId?.Length > 3 && areaId[2] == ':';

    /// <summary>Returns true if the area is in a state, given by its two-letter code.</summary>
    public static bool IsIn(string areaId, string state) => IsLocal(areaId) && areaId.StartsWith(state, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns true for the state itself or one of its legislative districts, such as "ocd-division/country:us/state:sc" or
    /// "ocd-division/country:us/state:sc/sldu:10", where a state's own lists have statewide and legislative races.
    /// </summary>
    public static bool IsStateOrLegislativeDistrict(string areaId, string state)
    {
        var division = StateHelper.DivisionId(state);
        return areaId.Equals(division, StringComparison.OrdinalIgnoreCase)
            || areaId.StartsWith(division + "/sldu:", StringComparison.OrdinalIgnoreCase)
            || areaId.StartsWith(division + "/sldl:", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="number">The state's four-digit district number.</param>
    public static string WisconsinSchool(string number) => $"wi:school:{number}";

    /// <summary>The addresses MyVote Wisconsin gives the same ballot, by the ID of their set of districts.</summary>
    public static string WisconsinBallot(Guid districtCombo) => $"wi:ballot:{districtCombo:D}";

    /// <summary>
    /// The extra Geocodio fields needed to find an address's local areas. Each one costs a lookup, so they are only used
    /// in states with a local source. Washington needs none, because its map has every local district.
    /// </summary>
    public static string GeocodioFields(string state) => state.ToUpperInvariant() switch
    {
        "CT" => ",census",
        // Only for Wilmington: the maps have every county and school district.
        "DE" => ",census",
        "MN" => ",census,school",
        "NC" => ",census,school",
        "OK" => ",census,school",
        // Only for towns: the map has every county's and city's districts.
        "VA" => ",census",
        "WI" => ",school",
        _ => ""
    };

    /// <summary>Returns the local areas an address is in, or none if its state has no local source.</summary>
    public static IEnumerable<string> ForAddress(string state, GeocodioResult result) => state.ToUpperInvariant() switch
    {
        "CT" => ConnecticutAreas.ForAddress(result),
        "DE" => DelawareAreas.ForAddress(result),
        "HI" => HawaiiAreas.ForAddress(result),
        "MN" => MinnesotaAreas.ForAddress(result),
        "NC" => NorthCarolinaAreas.ForAddress(result),
        "OK" => OklahomaAreas.ForAddress(result),
        "SC" => SouthCarolinaAreas.ForAddress(result),
        "VA" => VirginiaAreas.ForAddress(result),
        "WA" => WashingtonAreas.ForAddress(result),
        "WV" => WestVirginiaAreas.ForAddress(result),
        "WI" => SchoolNumbers(result.Fields, WisconsinSchools.Value).Select(WisconsinSchool),
        _ => []
    };

    /// <summary>Returns the state's numbers for an address's school districts. Some places have separate elementary and high school districts.</summary>
    public static IEnumerable<string> SchoolNumbers(GeocodioFields? fields, Dictionary<string, string> numbersByFederalCode)
    {
        var schools = fields?.SchoolDistricts;
        foreach (var district in new[] { schools?.Unified, schools?.Elementary, schools?.Secondary })
        {
            if (district?.LeaCode is { } code && numbersByFederalCode.TryGetValue(code, out var number)) yield return number;
        }
    }

    /// <summary>Reads a file of state numbers by federal (NCES) school district code.</summary>
    public static Dictionary<string, string> ReadCodes(string file)
    {
        using var stream = typeof(LocalAreas).Assembly.GetManifestResourceStream(file)!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
