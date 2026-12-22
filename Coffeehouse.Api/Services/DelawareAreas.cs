using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <param name="Areas">The areas the shape votes in, such as "county:003" and "county:003:district:10".</param>
public record DelawareShape(string[] Areas, int[][] Rings) : IPrecinct;

/// <summary>
/// Matches Delaware's local races to areas, and voters to the same areas. Boundaries come from the state's map service, and
/// each election district's county council district from what its voters were given (see update_delaware_areas.py).
/// Counties use their census codes, school districts their names. An area that isn't known is left out.
/// </summary>
public static class DelawareAreas
{
    private const string Prefix = "de:";

    /// <summary>Wilmington's census place code. Wilmington Manor, outside the city, is another place.</summary>
    private const string WilmingtonPlace = "77580";

    private static readonly Dictionary<string, string> CountyCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["New Castle"] = "003", ["Kent"] = "001", ["Sussex"] = "005"
    };

    /// <summary>The school districts that elect boards, as update_delaware_areas.py names them.</summary>
    private static readonly HashSet<string> SchoolDistricts =
    [
        "appoquinimink", "brandywine", "christina", "colonial", "red-clay", "caesar-rodney", "capital", "lake-forest",
        "milford", "smyrna", "cape-henlopen", "delmar", "indian-river", "laurel", "seaford", "woodbridge"
    ];

    private static readonly PrecinctMap<DelawareShape> Counties = new("DelawareCounties.json.gz");
    private static readonly PrecinctMap<DelawareShape> Schools = new("DelawareSchools.json.gz");
    private static readonly PrecinctMap<DelawareShape> Wilmington = new("DelawareWilmington.json.gz");

    /// <summary>Returns the local areas an address is in.</summary>
    public static IEnumerable<string> ForAddress(GeocodioResult result)
    {
        IEnumerable<string> Areas(DelawareShape s) => s.Areas.Select(a => Prefix + a);
        var areas = Counties.AreasAt(result, Areas).Concat(Schools.AreasAt(result, Areas)).ToList();

        // The council map only covers the city, so whether the address is in it comes from the census place Geocodio
        // returns, with or without the state's code.
        var census = result.Fields?.Census?.OrderByDescending(c => c.Key, StringComparer.Ordinal).Select(c => c.Value).FirstOrDefault();
        if (census?.Place?.Fips is { Length: >= 5 } place && place[^5..] == WilmingtonPlace)
        {
            areas.Add(Prefix + "city:wilmington");
            areas.AddRange(Wilmington.AreasAt(result, Areas));
        }
        return areas;
    }

    /// <summary>
    /// Returns the area that votes on an office from the state's candidate lists, or null if it isn't local.
    /// </summary>
    /// <param name="office">Such as "New Castle County Council District 10", "Kent County Sheriff" or "City of Wilmington Mayor".</param>
    public static string? ForOffice(string office)
    {
        office = Regex.Replace(office, @"\s+", " ").Trim();
        if (Regex.Match(office, @"^City of Wilmington City Council District (\d+)$", RegexOptions.IgnoreCase) is { Success: true } ward)
        {
            return $"{Prefix}city:wilmington:district:{int.Parse(ward.Groups[1].Value)}";
        }
        if (office.StartsWith("City of Wilmington ", StringComparison.OrdinalIgnoreCase)) return Prefix + "city:wilmington";

        var county = Regex.Match(office, @"^(New Castle|Kent|Sussex) County\b(?:.*\b(?:Council|Levy Court) District (\d+)$)?", RegexOptions.IgnoreCase);
        if (!county.Success) return null;
        var code = CountyCodes[county.Groups[1].Value];
        return county.Groups[2].Success ? $"{Prefix}county:{code}:district:{int.Parse(county.Groups[2].Value)}" : $"{Prefix}county:{code}";
    }

    /// <summary>Returns the area that votes for a school board seat, or null if the school district isn't known.</summary>
    /// <param name="schoolDistrict">Such as "Red Clay School District" or "Milford School District **".</param>
    /// <param name="seat">Such as "Nominating District C", "At-Large" or, in Indian River, "District 1".</param>
    public static string? ForSchoolSeat(string schoolDistrict, string seat)
    {
        var name = SchoolSlug(schoolDistrict);
        if (!SchoolDistricts.Contains(name)) return null;
        // Only Indian River's members are elected by the voters of their own district (14 Del. C. § 1068).
        if (name == "indian-river")
        {
            return Regex.Match(seat, @"(\d+)\s*$") is { Success: true } number
                ? $"{Prefix}school:indian-river:district:{int.Parse(number.Groups[1].Value)}"
                : null;
        }
        return $"{Prefix}school:{name}";
    }

    /// <summary>Returns the area of a whole school district, or null if it isn't known.</summary>
    public static string? ForSchoolDistrict(string schoolDistrict) =>
        SchoolDistricts.Contains(SchoolSlug(schoolDistrict)) ? $"{Prefix}school:{SchoolSlug(schoolDistrict)}" : null;

    /// <summary>"Red Clay Consolidated School District" becomes "red-clay". update_delaware_areas.py does the same.</summary>
    public static string SchoolSlug(string name)
    {
        var words = Regex.Replace(name.ToLowerInvariant(), "school district|consolidated|school board", " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length > 0);
        return string.Join('-', words);
    }
}
