using System.Text.Json;
using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <param name="Districts">The wards and districts the whole precinct is in, such as "city:12000:DISTRICT 4".</param>
public record NorthCarolinaPrecinct(string[] Districts, int[][] Rings) : IPrecinct;

/// <summary>
/// Matches the contests in North Carolina's election files to areas, and voters to the same areas. The codes, and who votes
/// on each seat, come from past ballots (see update_north_carolina_areas.py). A seat that isn't known is left out.
/// </summary>
public static class NorthCarolinaAreas
{
    private const string Prefix = "nc:";

    /// <param name="Counties">Three-digit census code by county name.</param>
    /// <param name="Cities">Five-digit census code by city, town or village name.</param>
    /// <param name="Schools">Federal (NCES) district code by school board name.</param>
    /// <param name="Seats">Who votes on a seat: "county", "district", or "whole" for the whole city or school district.</param>
    private record ContestData(Dictionary<string, string> Counties, Dictionary<string, string> Cities,
        Dictionary<string, string> Schools, Dictionary<string, string> Seats);

    /// <param name="Body">The city, county or school district, such as "city:12000".</param>
    /// <param name="Seat">What tells its seats apart, such as "DISTRICT 4".</param>
    private record Contest(string Body, string Seat);

    private static readonly Lazy<ContestData> Data = new(() =>
    {
        using var stream = typeof(NorthCarolinaAreas).Assembly.GetManifestResourceStream("NorthCarolinaContests.json")!;
        return JsonSerializer.Deserialize<ContestData>(stream, JsonSerializerOptions.Web)!;
    });

    private static readonly PrecinctMap<NorthCarolinaPrecinct> Precincts = new("NorthCarolinaPrecincts.json.gz");

    /// <summary>Seats elected by the whole city, county or school district. The script has the same list.</summary>
    private static readonly HashSet<string> WholeSeats =
        ["", "AT-LARGE", "MAYOR", "CHAIRMAN", "COUNTY-WIDE", "SHERIFF", "CLERK SUPERIOR COURT", "REGISTER DEEDS", "CORONER", "TAX COLLECTOR"];

    /// <summary>Statewide and court races, which aren't local, and boards whose boundaries aren't known.</summary>
    private static readonly Regex NotCovered = new("^(US|NC) |DISTRICT ATTORNEY|PRESIDENT|^CONST|SANITARY|WATER AND SEWER|WATER BOARD|HOSPITAL");

    /// <summary>Returns the local areas an address is in.</summary>
    public static IEnumerable<string> ForAddress(GeocodioResult result)
    {
        var census = result.Fields?.Census?.OrderByDescending(c => c.Key, StringComparer.Ordinal).Select(c => c.Value).FirstOrDefault();
        var areas = new List<string>();
        if (census?.CountyFips is { Length: 5 } county && county.StartsWith("37")) areas.Add($"{Prefix}county:{county[2..]}");
        // Geocodio gives the place with or without the state's code.
        if (census?.Place?.Fips is { Length: >= 5 } place) areas.Add($"{Prefix}city:{place[^5..]}");

        var schools = result.Fields?.SchoolDistricts;
        areas.AddRange(new[] { schools?.Unified, schools?.Elementary, schools?.Secondary }
            .Where(s => s?.LeaCode != null).Select(s => $"{Prefix}school:{s!.LeaCode}").Distinct());

        // A precinct can reach outside a city, so its wards only count for voters in the city.
        return areas.Concat(Precincts.AreasAt(result, p => p.Districts.Select(d => Prefix + d))
            .Where(d => areas.Any(a => d.StartsWith(a + ":", StringComparison.Ordinal))));
    }

    /// <summary>Returns the area that votes on a contest, or null if it isn't local or isn't known.</summary>
    /// <param name="county">Name of the county the contest is listed under.</param>
    public static string? ForContest(string contest, string county, bool primary)
    {
        var text = Clean(Regex.Replace(contest, @"\((UNEXPIRED|VOTE)[^)]*\)", "", RegexOptions.IgnoreCase));
        if (NotCovered.IsMatch(text)) return null;
        var ownCounty = Data.Value.Counties.GetValueOrDefault(Clean(county)) is { } code ? $"{Prefix}county:{code}" : null;
        // Soil and water supervisors are elected by the whole county.
        if (text.Contains("SOIL AND WATER")) return ownCounty;

        if (Parse(text) is not { } found) return null;
        if (WholeSeats.Contains(found.Seat)) return Prefix + found.Body;
        return Data.Value.Seats.GetValueOrDefault($"{found.Body}|{found.Seat}|{(primary ? "primary" : "general")}") switch
        {
            "county" => ownCounty,
            "whole" => Prefix + found.Body,
            // Two seats in one district cover the same area.
            "district" => $"{Prefix}{found.Body}:{(Regex.IsMatch(found.Seat, "DISTRICT|WARD") ? Regex.Replace(found.Seat, @" SEAT \w+$", "") : found.Seat)}",
            _ => null
        };
    }

    /// <summary>Returns the city or county that votes on a referendum, or null if it is for another area or only part of one.</summary>
    public static string? ForReferendum(string title)
    {
        var text = Clean(title);
        if (text.Contains("DISTRICT")) return null;
        if (City(text) is { } city) return Prefix + city.Body;
        return Regex.Match(text, "^(.+?) (COUNTY|BOARD OF)") is { Success: true } match
            && Data.Value.Counties.TryGetValue(match.Groups[1].Value, out var county) ? $"{Prefix}county:{county}" : null;
    }

    // The script reads contests the same way, so change both together.
    private static Contest? Parse(string text)
    {
        var school = Regex.Match(text, "^(.*?) ?(?:SCHOOLS |CO )?(?:BOARD OF EDUCATION|BD OF EDUCATION|BD OF EDU|SCHOOL BOARD(?! OF))(.*)");
        if (school.Success)
        {
            return Data.Value.Schools.TryGetValue(school.Groups[1].Value, out var lea) ? new($"school:{lea}", Seat(school.Groups[2].Value)) : null;
        }
        var county = Regex.Match(text, @"^(.+?) (?:COUNTY|BD OF|BOARD OF)\b(.*)");
        if (!text.Contains(" OF ") || !Regex.IsMatch(text, "^(CITY|TOWN|VILLAGE) OF "))
        {
            if (county.Success && Data.Value.Counties.TryGetValue(county.Groups[1].Value, out var code))
            {
                return new($"county:{code}", Seat(county.Groups[2].Value));
            }
        }
        return City(text);
    }

    private static Contest? City(string text)
    {
        var match = Regex.Match(text, "^(?:CITY|TOWN|VILLAGE) OF (.*)");
        if (!match.Success && !Regex.IsMatch(text, "^(MOREHEAD CITY|GRANDFATHER VILLAGE|FOXFIRE VILLAGE|CHIMNEY ROCK VILLAGE) ")) return null;

        var rest = Regex.Replace(match.Success ? match.Groups[1].Value : text, "^MT ", "MOUNT ");
        // The longest name wins, because some names start with another one.
        var name = Data.Value.Cities.Keys.Where(c => rest == c || rest.StartsWith(c + " ", StringComparison.Ordinal)).MaxBy(c => c.Length);
        return name == null ? null : new($"city:{Data.Value.Cities[name]}", Seat(rest[name.Length..]));
    }

    private static string Clean(string text) => Regex.Replace(Regex.Replace(text.ToUpperInvariant(), "[.']", ""), @"\s+", " ").Trim();

    /// <summary>Returns the part of an office that tells seats apart: "CITY COUNCIL DISTRICT 04" becomes "DISTRICT 4".</summary>
    private static string Seat(string office)
    {
        office = Regex.Replace(office, @"\b(TOWN|CITY|VILLAGE|COUNCIL|COUNCILM[AE]N|COUNCILMEMBER|MEMBERS?|COMMISSIONERS?|ALDERM[AE]N|BOARD|BD|OF)\b", " ");
        office = Regex.Replace(office, @"\bDIST\b", "DISTRICT");
        office = Regex.Replace(office, @"\b0+(?=\d)", "");
        return Regex.Replace(Regex.Replace(office, "[^A-Z0-9 -]", " "), @"\s+", " ").Trim();
    }
}
