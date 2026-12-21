using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Connecticut's local areas: its 169 towns, by census code (county subdivision), such as "ct:town:52070" for New Haven.
/// Cities are run together with their towns, so every local office belongs to one town. BallotData/ConnecticutTowns.json
/// gives each town's code by the name the Secretary of the State's election site uses.
/// </summary>
public static class ConnecticutAreas
{
    private static readonly Lazy<Dictionary<string, string>> Codes = new(() =>
        new Dictionary<string, string>(LocalAreas.ReadCodes("ConnecticutTowns.json"), StringComparer.OrdinalIgnoreCase));

    private static readonly Lazy<Dictionary<string, string>> Names = new(() => Codes.Value.ToDictionary(t => t.Value, t => t.Key));

    /// <summary>
    /// A ward, district or other part of a town: "Board of Alder Ward 1", "Council Members District 130", "Councilman Area 2"
    /// and "Representative Town Meeting 3rd District". There is no map of them, so they are left out.
    /// </summary>
    private static readonly Regex PartOfTown = new(@"\b(Wards?|Districts?|Dist|Area|Precinct|Voting Districts?)\b", RegexOptions.IgnoreCase);

    public static string Town(string code) => $"ct:town:{code}";

    /// <summary>Returns the area of a town the election site names, or null if it isn't known.</summary>
    public static string? ForTown(string name) => Codes.Value.TryGetValue(name.Trim(), out var code) ? Town(code) : null;

    /// <summary>Returns the town's name, such as "New Haven".</summary>
    public static string? TownName(string areaId) =>
        areaId.StartsWith("ct:town:") && Names.Value.TryGetValue(areaId["ct:town:".Length..], out var name) ? name : null;

    /// <summary>Returns the town's area if the whole town votes on the office, or null if only part of it does.</summary>
    public static string? ForRace(string town, string office) => PartOfTown.IsMatch(office) ? null : ForTown(town);

    /// <summary>Returns an address's town, from the census code Geocodio gives.</summary>
    public static IEnumerable<string> ForAddress(GeocodioResult result)
    {
        var census = result.Fields?.Census?.OrderByDescending(c => c.Key, StringComparer.Ordinal).Select(c => c.Value).FirstOrDefault();
        if (census?.CountyFips?.StartsWith("09") == true && census.CountySubdivision?.Fips is { Length: 5 } code && Names.Value.ContainsKey(code))
        {
            yield return Town(code);
        }
    }
}
