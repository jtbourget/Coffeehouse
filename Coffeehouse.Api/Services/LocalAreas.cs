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
    /// Returns true for a state legislative district in a state, such as "ocd-division/country:us/state:sc/sldu:10". A state's
    /// own list can have special elections for the legislature before Google publishes them.
    /// </summary>
    public static bool IsLegislativeDistrict(string areaId, string state) =>
        areaId.StartsWith(StateHelper.DivisionId(state) + "/sld", StringComparison.OrdinalIgnoreCase)
        && (areaId.Contains("/sldu:", StringComparison.OrdinalIgnoreCase) || areaId.Contains("/sldl:", StringComparison.OrdinalIgnoreCase));

    /// <param name="number">The state's four-digit district number.</param>
    public static string WisconsinSchool(string number) => $"wi:school:{number}";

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
