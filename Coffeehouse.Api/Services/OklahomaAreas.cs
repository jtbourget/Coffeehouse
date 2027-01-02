using System.Text.Json;
using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <param name="Areas">The areas the shape votes in, such as "school:4022800:3" or "city:55000:ward:5".</param>
public record OklahomaShape(string[] Areas, int[][] Rings) : IPrecinct;

/// <summary>
/// Matches the State Election Board's list of elections to areas, and voters to the same areas. School districts and cities
/// use the census codes Geocodio gives; wards and school board zones that are voted on only by their own voters come from
/// the University of Oklahoma's maps (see update_oklahoma_areas.py). A race whose area isn't known is left out.
/// </summary>
public static class OklahomaAreas
{
    private const string Prefix = "ok:";

    /// <param name="Schools">Census code by school district name, such as "Hinton Public Schools".</param>
    /// <param name="Places">Five-digit census code by city or town name, such as "Yukon".</param>
    /// <param name="ZonedSchools">School districts whose board members are elected only by the voters of their zone.</param>
    /// <param name="WardCities">Cities with wards: true if each ward elects its own, false if the whole city votes.</param>
    private record AreaData(Dictionary<string, string> Schools, Dictionary<string, string> Places, HashSet<string> ZonedSchools,
        Dictionary<string, bool> WardCities);

    private static readonly Lazy<AreaData> Data = new(() =>
    {
        using var stream = typeof(OklahomaAreas).Assembly.GetManifestResourceStream("OklahomaAreas.json")!;
        return JsonSerializer.Deserialize<AreaData>(stream, JsonSerializerOptions.Web)!;
    });

    /// <summary>The list's names for districts that have since merged or been renamed, by their census name.</summary>
    private static readonly Dictionary<string, string> SchoolAliases = new()
    {
        ["FARGOGAGE"] = "Fargo Public Schools",
        ["ARAPAHOBUTLER"] = "Arapaho Public Schools"
    };

    /// <summary>Census code by name key. Names two districts share, such as "Grand View", are left out.</summary>
    private static readonly Lazy<Dictionary<string, string>> SchoolsByKey = new(() =>
    {
        var codes = Data.Value.Schools.GroupBy(s => SchoolKey(s.Key)).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().Value);
        foreach (var (alias, name) in SchoolAliases)
        {
            if (Data.Value.Schools.TryGetValue(name, out var code)) codes.TryAdd(alias, code);
        }
        return codes;
    });

    private static readonly Lazy<Dictionary<string, string>> PlacesByName = new(() =>
        Data.Value.Places.ToDictionary(p => p.Key.ToUpperInvariant(), p => p.Value));

    private static readonly PrecinctMap<OklahomaShape> Wards = new("OklahomaWards.json.gz");

    /// <summary>Guesses that place an address only by its ZIP code, city or county can give the wrong district.</summary>
    private static readonly HashSet<string> Vague = new(StringComparer.OrdinalIgnoreCase) { "place", "county", "state" };

    /// <summary>"HINTON PUBLIC SCHOOLS" and "Hinton Public Schools" both become "HINTON". update_oklahoma_areas.py makes the same key.</summary>
    public static string SchoolKey(string name)
    {
        name = name.ToUpperInvariant().Replace("&", " AND ");
        name = Regex.Replace(name, @"\b(PUBLIC SCHOOLS?|SCHOOLS?|SCHOOL DISTRICT|PS|UNIFIED DIST(RICT)?|UNIFIED)\b", " ");
        return Regex.Replace(name, "[^A-Z0-9]", "");
    }

    /// <summary>A school district on the list, such as "HINTON PUBLIC SCHOOLS", or null if it isn't known.</summary>
    public static string? SchoolCode(string name) => SchoolsByKey.Value.GetValueOrDefault(SchoolKey(name));

    /// <summary>"CITY OF YUKON" or "TOWN OF ACHILLE" gives the census code, or null.</summary>
    public static string? PlaceCode(string entity)
    {
        var match = Regex.Match(entity.Trim(), @"^(CITY|TOWN) OF (.+)$", RegexOptions.IgnoreCase);
        return match.Success ? PlacesByName.Value.GetValueOrDefault(Regex.Replace(match.Groups[2].Value.Trim(), @"\s+", " ").ToUpperInvariant()) : null;
    }

    public static string School(string code) => $"{Prefix}school:{code}";

    public static string SchoolZone(string code, int zone) => $"{Prefix}school:{code}:{zone}";

    public static string City(string code) => $"{Prefix}city:{code}";

    public static string CityWard(string code, int ward) => $"{Prefix}city:{code}:ward:{ward}";

    /// <summary>True if the district's board members are elected only by their zone.</summary>
    public static bool IsZoned(string schoolCode) => Data.Value.ZonedSchools.Contains(schoolCode);

    /// <summary>For a city with wards: true if each ward elects its own, false if the whole city votes; null if it isn't known.</summary>
    public static bool? ElectsByWard(string placeCode) => Data.Value.WardCities.TryGetValue(placeCode, out var byWard) ? byWard : null;

    /// <summary>"Choctaw County" or "CHOCTAW" becomes "ok:county:choctaw".</summary>
    public static string? ForCounty(string? county)
    {
        var name = Regex.Replace(county ?? "", @"\s+County$", "", RegexOptions.IgnoreCase).ToLowerInvariant();
        name = Regex.Replace(name, "[^a-z]", "");
        return name == "" ? null : $"{Prefix}county:{name}";
    }

    public static IEnumerable<string> ForAddress(GeocodioResult result)
    {
        if (Vague.Contains(result.AccuracyType ?? "")) return [];
        var areas = new List<string>();
        if (ForCounty(result.AddressComponents?.County) is { } county) areas.Add(county);

        var census = result.Fields?.Census?.OrderByDescending(c => c.Key, StringComparer.Ordinal).Select(c => c.Value).FirstOrDefault();
        // Geocodio gives the place with or without the state's code.
        if (census?.Place?.Fips is { Length: >= 5 } place) areas.Add(City(place[^5..]));

        var schools = result.Fields?.SchoolDistricts;
        areas.AddRange(new[] { schools?.Unified, schools?.Elementary, schools?.Secondary }
            .Where(s => s?.LeaCode != null).Select(s => School(s!.LeaCode!)).Distinct());

        // Wards and zones only count inside their own city or school district. The map has both, so they overlap.
        return areas.Concat(Wards.AreasWithin(result, s => s.Areas.Select(a => Prefix + a))
            .Where(w => areas.Any(a => w.StartsWith(a + ":", StringComparison.Ordinal)))).ToList();
    }
}
