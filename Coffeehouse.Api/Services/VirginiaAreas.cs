using System.Text.Json;
using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <param name="Districts">The county or city and the districts the precinct votes in, such as "county:041:DALE DISTRICT".</param>
public record VirginiaPrecinct(string[] Districts, int[][] Rings) : IPrecinct;

/// <summary>
/// Matches Virginia's local races to areas, and voters to the same areas. Boundaries come from the Department of Elections,
/// and which districts each precinct votes in from its past results (see update_virginia_areas.py). Counties and independent
/// cities use their census codes. An area that isn't known is left out.
/// </summary>
public static class VirginiaAreas
{
    private const string Prefix = "va:";

    /// <param name="Localities">Three-digit census code by county or city name, such as "CHESTERFIELD COUNTY".</param>
    /// <param name="Towns">Five-digit census code by town name.</param>
    /// <param name="Districts">The district names each county or city votes by, by its code.</param>
    private record AreaData(Dictionary<string, string> Localities, Dictionary<string, string> Towns, Dictionary<string, string[]> Districts);

    private static readonly Lazy<AreaData> Data = new(() =>
    {
        using var stream = typeof(VirginiaAreas).Assembly.GetManifestResourceStream("VirginiaAreas.json")!;
        return JsonSerializer.Deserialize<AreaData>(stream, JsonSerializerOptions.Web)!;
    });

    private static readonly PrecinctMap<VirginiaPrecinct> Precincts = new("VirginiaPrecincts.json.gz");

    /// <summary>Offices of a town, which are only voted on in the town.</summary>
    private static readonly Regex TownOffice = new(@"\bTOWN COUNCIL\b|\bMAYOR\b|\bRECORDER\b");

    /// <summary>Returns the local areas an address is in.</summary>
    public static IEnumerable<string> ForAddress(GeocodioResult result)
    {
        var areas = Precincts.AreasAt(result, p => p.Districts.Select(d => Prefix + d)).ToList();
        // Geocodio gives the place with or without the state's code. Only towns have their own races.
        var census = result.Fields?.Census?.OrderByDescending(c => c.Key, StringComparer.Ordinal).Select(c => c.Value).FirstOrDefault();
        if (census?.Place?.Fips is { Length: >= 5 } place && Data.Value.Towns.ContainsValue(place[^5..])) areas.Add($"{Prefix}town:{place[^5..]}");
        return areas;
    }

    /// <summary>Returns the area that votes on a race, or null if it isn't local or isn't known.</summary>
    /// <param name="locality">The county or city the race is listed under, such as "CHESTERFIELD COUNTY".</param>
    /// <param name="office">Such as "Member Board of Supervisors" or "Mayor - Belle Haven".</param>
    /// <param name="district">Such as "Dale District", "Town of Belle Haven" or "Galax City, Grayson County".</param>
    public static string? ForRace(string locality, string office, string district)
    {
        if (!Data.Value.Localities.TryGetValue(Clean(locality), out var code)) return null;
        var (title, area) = (Clean(office), Clean(district));

        if (TownOffice.IsMatch(title))
        {
            if (Town(area) is { } town) return town;
            // A town's wards, such as "Courtland Ward A" or "District 1", aren't on the map, so only races for the whole town are known.
            if (!IsLocality(area, code)) return null;
            // "Mayor - Belle Haven" with no district.
            if (Regex.Match(title, " (?:-|,) (?:TOWN OF )?(.+)$") is { Success: true } named && Town(named.Groups[1].Value) is { } titled) return titled;
            // A mayor of an independent city.
            return title.StartsWith("MAYOR") && locality.EndsWith("CITY", StringComparison.OrdinalIgnoreCase) ? $"{Prefix}county:{code}" : null;
        }
        if (Regex.IsMatch(title, @"HOUSE OF DELEGATES|SENATE|CONGRESS|PRESIDENT|GOVERNOR|ATTORNEY GENERAL")) return null;
        if (area.StartsWith("TOWN OF ")) return Town(area);
        if (IsLocality(area, code)) return $"{Prefix}county:{code}";

        var districts = Data.Value.Districts.GetValueOrDefault(code) ?? [];
        // The lists write "Dale District" or "Dale", and "Mt" for "Mount".
        var name = Regex.Replace(area, @"\bMT\b", "MOUNT");
        var found = districts.FirstOrDefault(d => d == name || d == name + " DISTRICT" || d + " DISTRICT" == name);
        if (found != null) return $"{Prefix}county:{code}:{found}";
        // Colonial Beach and West Point have their own school boards.
        return title.Contains("SCHOOL BOARD") ? Town(area) : null;
    }

    /// <summary>Returns the area that votes on a referendum, or null if it is for part of a county or city that isn't known.</summary>
    /// <param name="area">What the list says the referendum covers, such as "Locality" or "District". Older lists don't say.</param>
    public static string? ForReferendum(string locality, string? area, string text)
    {
        // A proposed constitutional amendment is on every ballot in the state.
        if (Clean(area ?? "") == "STATEWIDE") return StateHelper.DivisionId("VA");
        if (!Data.Value.Localities.TryGetValue(Clean(locality), out var code)) return null;
        // "Shall the Town of Stephens City contract a debt...".
        var towns = Regex.Matches(Clean(text), @"\bTOWN OF ([A-Z]+(?: [A-Z]+)?)").Select(m => Town(m.Groups[1].Value)
            ?? Town(m.Groups[1].Value.Split(' ')[0])).Distinct().ToList();
        if (towns.Count > 0) return towns.Count == 1 ? towns[0] : null;
        return string.IsNullOrWhiteSpace(area) || Clean(area) == "LOCALITY" ? $"{Prefix}county:{code}" : null;
    }

    /// <summary>Returns the name of a town, such as "Belle Haven" for "va:town:05912", or null if the area isn't a town.</summary>
    public static string? TownName(string areaId) => areaId.StartsWith(Prefix + "town:", StringComparison.Ordinal)
        && Data.Value.Towns.FirstOrDefault(t => t.Value == areaId[(Prefix.Length + 5)..]).Key is { } name ? OfficeNames.WithoutCapitals(name) : null;

    /// <summary>A blank area, or the county or city itself. An office shared by two localities lists both.</summary>
    private static bool IsLocality(string area, string code) =>
        area is "" or "AT LARGE" or "AT-LARGE" || area.Split(',').All(p => Data.Value.Localities.GetValueOrDefault(p.Trim()) is { } c) && area.Split(',')
            .Any(p => Data.Value.Localities[p.Trim()] == code);

    private static string? Town(string name)
    {
        name = Regex.Replace(Regex.Replace(name, "^TOWN OF ", ""), @"\bMT\b", "MOUNT").Replace("LACROSSE", "LA CROSSE");
        return Data.Value.Towns.TryGetValue(name, out var code) || Data.Value.Towns.TryGetValue(name + " CITY", out code) ? $"{Prefix}town:{code}" : null;
    }

    /// <summary>update_virginia_areas.py cleans names the same way, so change both together.</summary>
    public static string Clean(string text) =>
        Regex.Replace(Regex.Replace(text.ToUpperInvariant().Replace("&", " AND "), "[.']", ""), @"\s+", " ").Trim();
}
