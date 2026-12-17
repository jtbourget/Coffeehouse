using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <summary>A voting precinct with the numbers of the ward and districts it belongs to. Values the state leaves blank are null.</summary>
/// <param name="Soil">Name of the soil and water district.</param>
/// <param name="Hospital">Name of the hospital district.</param>
/// <param name="Park">Number of the park board district.</param>
public record MinnesotaPrecinct(string County, string City, string? Ward, string? Commissioner, string? Soil, string? Hospital,
    string? Park, string? ParkName, int[][] Rings) : IPrecinct;

/// <summary>
/// IDs for Minnesota counties, cities, townships, school districts, wards and other districts. They are built from the codes in the state's own
/// election files, so a voter is matched to a race by code and never by name.
/// </summary>
public static class MinnesotaAreas
{
    private const string Prefix = "mn:";

    private static readonly PrecinctMap<MinnesotaPrecinct> Precincts = new("MinnesotaPrecincts.json.gz");

    /// <summary>
    /// The state's number for each school district, by federal (NCES) district code. The first two digits are the district
    /// type, because Aitkin and Minneapolis are both number 1.
    /// </summary>
    private static readonly Lazy<Dictionary<string, string>> SchoolDistricts = new(() => LocalAreas.ReadCodes("MinnesotaSchoolDistricts.json"));

    /// <param name="number">The state's two-digit county number, such as 27 for Hennepin.</param>
    public static string County(string number) => $"{Prefix}county:{number}";

    /// <param name="fips">Five-digit code of the city or township.</param>
    public static string City(string fips) => $"{Prefix}city:{fips}";

    /// <param name="type">Two-digit district type, such as 01 for an independent district.</param>
    /// <param name="number">Four-digit district number.</param>
    public static string School(string type, string number) => $"{Prefix}school:{type}{number}";

    /// <param name="city">Five-digit code of the city.</param>
    public static string Ward(string city, string number) => $"{Prefix}ward:{city}:{Short(number)}";

    public static string Commissioner(string county, string number) => $"{Prefix}commissioner:{county}:{Short(number)}";

    /// <param name="side">North, South, East or West in counties with two soil and water districts; otherwise empty.</param>
    public static string Soil(string county, string side, string number) => $"{Prefix}soil:{county}{side.ToLowerInvariant()}:{Short(number)}";

    /// <param name="board">Code of the county or city that elects the park board.</param>
    public static string Park(string board, string number) => $"{Prefix}park:{board}:{Short(number)}";

    public static string Hospital(string name) => $"{Prefix}hospital:{name.ToLowerInvariant()}";

    /// <summary>The part of a city or township that is in a hospital district and elects its own board member.</summary>
    public static string HospitalCity(string city) => $"{Prefix}hospital-city:{city}";

    /// <summary>Returns the local areas an address is in.</summary>
    public static IEnumerable<string> ForAddress(GeocodioResult result) =>
        (result.Fields == null ? [] : FromCodes(result.Fields)).Concat(Precincts.AreasAt(result, ForPrecinct));

    public static IEnumerable<string> ForPrecinct(MinnesotaPrecinct precinct)
    {
        var county = precinct.County.PadLeft(2, '0');
        if (precinct.Ward is { } ward) yield return Ward(precinct.City, ward.Replace("W-", ""));
        if (precinct.Commissioner is { } commissioner) yield return Commissioner(county, commissioner);
        if (precinct.Park is { } park)
        {
            yield return Park(precinct.ParkName?.StartsWith("Minneapolis") == true ? precinct.City : county, park);
        }
        if (precinct.Hospital is { } hospital)
        {
            yield return Hospital(hospital);
            yield return HospitalCity(precinct.City);
        }
        if (precinct.Soil is { } soil)
        {
            // "Anoka District 2" votes only for its own supervisor. Elsewhere everyone votes for all five.
            var own = Regex.Match(soil, @" District (\d+)$");
            var side = Regex.Match(soil, @"\b(North|South|East|West)\b").Value;
            foreach (var number in own.Success ? [own.Groups[1].Value] : new[] { "1", "2", "3", "4", "5" })
            {
                yield return Soil(county, side, number);
            }
        }
    }

    /// <summary>"01" and "1" are the same district.</summary>
    private static string Short(string number) => number.TrimStart('0').ToUpperInvariant();

    /// <summary>Returns the county, city or township, and school district from the codes Geocodio gives for an address.</summary>
    private static IEnumerable<string> FromCodes(GeocodioFields fields)
    {
        var census = fields.Census?.OrderByDescending(c => c.Key, StringComparer.Ordinal).Select(c => c.Value).FirstOrDefault();

        // The state numbers its counties in the same order as the census, which uses only odd numbers (Hennepin: 27 and 053).
        if (census?.CountyFips is { Length: 5 } county && county.StartsWith("27") && int.TryParse(county[2..], out var code))
        {
            yield return County($"{(code + 1) / 2:00}");
        }
        if (census?.CountySubdivision?.Fips is { Length: 5 } city) yield return City(city);

        foreach (var number in LocalAreas.SchoolNumbers(fields, SchoolDistricts.Value)) yield return School(number[..2], number[2..]);
    }
}
