using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <summary>
/// West Virginia's local races are all elected county-wide, so a voter's only local area is their county, which Geocodio gives
/// with every address.
/// </summary>
public static class WestVirginiaAreas
{
    private const string Prefix = "wv:county:";

    /// <summary>Guesses that place an address only by its ZIP code, city or county can give the wrong county.</summary>
    private static readonly HashSet<string> Vague = new(StringComparer.OrdinalIgnoreCase) { "place", "county", "state" };

    /// <summary>"Kanawha County" or "KANAWHA" becomes "wv:county:kanawha".</summary>
    public static string? ForCounty(string? county)
    {
        var name = Regex.Replace(county ?? "", @"\s+County$", "", RegexOptions.IgnoreCase).ToLowerInvariant();
        name = Regex.Replace(name, "[^a-z]", "");
        return name == "" ? null : Prefix + name;
    }

    public static IEnumerable<string> ForAddress(GeocodioResult result)
    {
        if (Vague.Contains(result.AccuracyType ?? "") || ForCounty(result.AddressComponents?.County) is not { } county) yield break;
        yield return county;
    }
}
