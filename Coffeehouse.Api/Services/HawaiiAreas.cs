using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <param name="Areas">The areas the shape votes in, such as "county:honolulu:district:4".</param>
public record HawaiiShape(string[] Areas, int[][] Rings) : IPrecinct;

/// <summary>
/// Matches Hawaii's county races to areas, and voters to the same areas. Each county is its own islands, so Geocodio's county
/// is enough for county-wide races. Honolulu and Hawaii County elect council members by district, from the Hawaii Statewide
/// GIS Program's maps (see update_hawaii_areas.py). Kalawao County has no elected offices of its own and is left out.
/// </summary>
public static class HawaiiAreas
{
    private const string Prefix = "hi:";

    private static readonly HashSet<string> Counties = ["honolulu", "hawaii", "maui", "kauai"];

    private static readonly PrecinctMap<HawaiiShape> Councils = new("HawaiiCouncils.json.gz");

    /// <summary>"Honolulu County" or "HONOLULU" becomes "hi:county:honolulu"; a county that doesn't elect anyone gives null.</summary>
    public static string? ForCounty(string? county)
    {
        var name = Regex.Replace(county ?? "", @"\s+County$", "", RegexOptions.IgnoreCase).Trim().ToLowerInvariant();
        // Geocodio can spell the islands' names with Hawaiian marks.
        name = Regex.Replace(name.Normalize(System.Text.NormalizationForm.FormD), "[^a-z]", "");
        return Counties.Contains(name) ? $"{Prefix}county:{name}" : null;
    }

    public static string ForDistrict(string county, int number) => $"{Prefix}county:{county}:district:{number}";

    /// <summary>"IV" or "4" becomes 4. Councils have nine districts.</summary>
    public static int? DistrictNumber(string number)
    {
        if (int.TryParse(number, out var value)) return value is >= 1 and <= 9 ? value : null;
        string[] roman = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX"];
        var index = Array.IndexOf(roman, number.ToUpperInvariant());
        return index < 0 ? null : index + 1;
    }

    public static IEnumerable<string> ForAddress(GeocodioResult result)
    {
        // Every ZIP code and town is on one island, so only an address placed somewhere in the state is too vague.
        if (result.AccuracyType == "state" || ForCounty(result.AddressComponents?.County) is not { } county) return [];
        // Near a boundary, the map gives no district, because a race for the wrong district is worse than a missing one.
        return Councils.AreasAt(result, s => s.Areas.Select(a => Prefix + a)).Where(a => a.StartsWith(county + ":")).Prepend(county).ToList();
    }
}
