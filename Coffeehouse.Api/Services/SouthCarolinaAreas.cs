using System.Text.Json;
using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <param name="Areas">The area the shape is, such as "county:aiken:council:3" or "school:anderson:1:seat:5".</param>
public record SouthCarolinaShape(string[] Areas, int[][] Rings) : IPrecinct;

/// <summary>
/// Matches South Carolina's local races to areas, and voters to the same areas. A voter's county comes from Geocodio; their
/// solicitor circuit is a group of whole counties; county council districts, towns, town council districts, school districts
/// and school board seats come from the Revenue and Fiscal Affairs Office's statewide maps (see update_south_carolina_areas.py).
/// </summary>
public static class SouthCarolinaAreas
{
    private const string Prefix = "sc:";

    public record County(string Name, int Circuit);

    /// <param name="Id">"city:aiken", without the state.</param>
    /// <param name="Districts">The council districts of a town that elects its council by district; empty if it doesn't.</param>
    public record Town(string Id, string Name, string County, int[] Districts);

    /// <param name="Id">"school:anderson:1", or "school:aiken" in a county with one school district.</param>
    /// <param name="Number">The state's number for the district within its county, if the county has several.</param>
    /// <param name="Names">Other names the district goes by, such as "Fort Mill" for York 4.</param>
    /// <param name="Counties">The counties it is in, whose offices list its races.</param>
    /// <param name="Seats">The board's seats by number, with the name the district uses ("Area 5" or "District 5"). Empty if the whole board is elected at large.</param>
    public record School(string Id, string Name, string County, string[] Counties, int? Number, string[] Names, Dictionary<string, string> Seats);

    private record Data(Dictionary<string, County> Counties, Dictionary<string, int[]> Councils, List<Town> Towns, List<School> Schools);

    private static readonly Lazy<Data> Areas = new(() =>
    {
        using var stream = typeof(SouthCarolinaAreas).Assembly.GetManifestResourceStream("SouthCarolinaAreas.json")!;
        return JsonSerializer.Deserialize<Data>(stream, JsonSerializerOptions.Web)!;
    });

    private static readonly PrecinctMap<SouthCarolinaShape> Map = new("SouthCarolinaMap.json.gz");

    /// <summary>Guesses that place an address only by its ZIP code, city or county can give the wrong county.</summary>
    private static readonly HashSet<string> Vague = new(StringComparer.OrdinalIgnoreCase) { "place", "county", "state" };

    /// <summary>"St. George" becomes "stgeorge". The update script makes the same IDs.</summary>
    public static string Slug(string? name) => Regex.Replace((name ?? "").ToLowerInvariant(), "[^a-z]", "");

    /// <summary>"McCormick County" or "MCCORMICK" becomes "mccormick"; null if it isn't a South Carolina county.</summary>
    public static string? CountyKey(string? county)
    {
        var key = Slug(Regex.Replace(county ?? "", @"\s+County\s*$", "", RegexOptions.IgnoreCase));
        return Areas.Value.Counties.ContainsKey(key) ? key : null;
    }

    public static string CountyName(string county) => Areas.Value.Counties[county].Name;

    public static string ForCounty(string county) => $"{Prefix}county:{county}";

    public static string ForCircuit(int circuit) => $"{Prefix}circuit:{circuit}";

    /// <summary>The area of a county council district, or null if the county's map has no such district.</summary>
    public static string? ForCouncilDistrict(string county, int district) =>
        Areas.Value.Councils.TryGetValue(county, out var districts) && districts.Contains(district) ? $"{Prefix}county:{county}:council:{district}" : null;

    public static string ForTown(Town town) => Prefix + town.Id;

    public static string ForTownDistrict(Town town, int district) => $"{Prefix}{town.Id}:district:{district}";

    public static string ForSchool(School school) => Prefix + school.Id;

    public static string ForSchoolSeat(School school, int seat) => $"{Prefix}{school.Id}:seat:{seat}";

    public static IReadOnlyList<Town> Towns => Areas.Value.Towns;

    public static IEnumerable<School> SchoolsIn(string county) => Areas.Value.Schools.Where(s => s.Counties.Contains(county));

    public static IReadOnlyList<School> Schools => Areas.Value.Schools;

    public static IEnumerable<string> ForAddress(GeocodioResult result)
    {
        if (Vague.Contains(result.AccuracyType ?? "") || CountyKey(result.AddressComponents?.County) is not { } county) return [];
        // Near a boundary, the map gives no district, because a race for the wrong district is worse than a missing one.
        var mapped = Map.AreasWithin(result, s => s.Areas.Select(a => Prefix + a));
        return new[] { ForCounty(county), ForCircuit(Areas.Value.Counties[county].Circuit) }.Concat(mapped).Distinct().ToList();
    }
}
