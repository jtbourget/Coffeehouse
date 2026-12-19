using System.Text.Json;
using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <param name="Districts">The county and the state's codes for every local district the piece is in, such as "county:17" and "CTW170040".</param>
public record WashingtonPrecinct(string[] Districts, int[][] Rings) : IPrecinct;

/// <summary>
/// Matches Washington's local races to districts, and voters to the same districts. The codes and boundaries come from the
/// Secretary of State (see update_washington_areas.py). A district that isn't known is left out.
/// </summary>
public static class WashingtonAreas
{
    private const string Prefix = "wa:";

    /// <param name="Districts">The state's code by district name.</param>
    public record County(string Name, Dictionary<string, string> Districts);

    /// <summary>Counties by the state's two-digit number.</summary>
    public static IReadOnlyDictionary<string, County> Counties => Data.Value;

    private static readonly Lazy<Dictionary<string, County>> Data = new(() =>
    {
        using var stream = typeof(WashingtonAreas).Assembly.GetManifestResourceStream("WashingtonDistricts.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, County>>(stream, JsonSerializerOptions.Web)!;
    });

    /// <summary>Codes by county and simplified name. A code is null if two districts have the same simplified name.</summary>
    private static readonly Lazy<Dictionary<(string County, string Name), string?>> SimplifiedNames = new(() => Data.Value
        .SelectMany(c => c.Value.Districts.Select(d => (County: c.Key, Name: Simplify(d.Key), Code: d.Value)))
        .GroupBy(d => (d.County, d.Name))
        .ToDictionary(g => g.Key, g => g.Select(d => d.Code).Distinct().Count() == 1 ? g.First().Code : null));

    private static readonly PrecinctMap<WashingtonPrecinct> Precincts = new("WashingtonPrecincts.json.gz");

    /// <summary>Statewide races, and party officers elected by one precinct.</summary>
    private static readonly HashSet<string> NotLocal = ["LEGISLATIVE", "CONGRESSIONAL", "JUDICIAL", "STATEWIDE", "PRECINCT"];

    /// <summary>Returns the local areas an address is in.</summary>
    public static IEnumerable<string> ForAddress(GeocodioResult result) =>
        Precincts.AreasAt(result, p => p.Districts.Select(d => Prefix + d));

    /// <summary>Returns the area that votes on a race, or null if it isn't local or isn't known.</summary>
    /// <param name="type">Kind of district, such as "City/Town".</param>
    /// <param name="county">The state's number for a county the race is listed under.</param>
    public static string? ForRace(string type, string district, string county)
    {
        type = Clean(type);
        if (NotLocal.Contains(type) || !Data.Value.TryGetValue(county, out var known)) return null;
        if (type == "COUNTYWIDE") return $"{Prefix}county:{county}";

        var name = Clean(district);
        if (known.Districts.TryGetValue(name, out var code)) return Prefix + code;
        // Counties sometimes change how they write a name. Only the county's own districts are tried, because a name
        // such as "Fire District 2" can also be the neighbor's. A race in several counties is listed under each of them.
        return SimplifiedNames.Value.GetValueOrDefault((county, Simplify(name))) is { } other && other.Substring(3, 2) == county
            ? Prefix + other : null;
    }

    /// <summary>Returns the area that votes on a measure, or null if it isn't local.</summary>
    /// <param name="jurisdiction">The state's district code, or "3" for the whole county.</param>
    public static string? ForMeasure(string? jurisdiction, string? county)
    {
        if (jurisdiction == "3") return county != null && Data.Value.ContainsKey(county) ? $"{Prefix}county:{county}" : null;
        return Regex.IsMatch(jurisdiction ?? "", @"^[A-Z]{3}\d{6}$") ? Prefix + jurisdiction : null;
    }

    private static string Clean(string text) => Regex.Replace(text.Trim().ToUpperInvariant(), @"\s+", " ");

    /// <summary>
    /// "SCHOOL DISTRICT 160 - RITZVILLE" and "RITZVILLE SCHOOL DISTRICT NO. 160" become the same. Numbers keep their order,
    /// so that "PORT 1 DISTRICT 2" and "PORT 2 DISTRICT 1" stay different.
    /// </summary>
    private static string Simplify(string name)
    {
        var parts = Regex.Matches(Regex.Replace(name, "['.]", ""), "[A-Z]+|[0-9]+").Select(m => m.Value).ToList();
        var words = parts.Where(p => !char.IsDigit(p[0])).Select(w => w switch
        {
            "DIST" => "DISTRICT",
            "DEPT" => "DEPARTMENT",
            "REC" or "RECREATIONAL" => "RECREATION",
            "PARKS" => "PARK",
            "SCH" or "SCHOOLS" => "SCHOOL",
            "CO" => "COUNTY",
            "METRO" or "METROPOLITIAN" => "METROPOLITAN",
            _ => w
        }).Where(w => w is not ("NO" or "AND" or "THE" or "OF" or "PROTECTION" or "PUBLIC")).Order(StringComparer.Ordinal);
        return string.Join(' ', words.Concat(parts.Where(p => char.IsDigit(p[0])).Select(n => n.TrimStart('0'))));
    }
}
