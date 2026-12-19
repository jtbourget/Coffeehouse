using System.Globalization;
using System.Text.RegularExpressions;

namespace Coffeehouse.Api.Services;

/// <summary>Makes the names in states' election files easier to read.</summary>
public static class OfficeNames
{
    /// <summary>"CITY OF CHARLOTTE CITY COUNCIL DISTRICT 04" becomes "City of Charlotte City Council District 4".</summary>
    public static string Display(string name) => Regex.Replace(WithoutCapitals(name), @"\b0+(?=\d)", "");

    /// <summary>Changes a name in capitals to title case. Other names only lose extra spaces.</summary>
    public static string WithoutCapitals(string name)
    {
        name = Regex.Replace(name.Trim(), @"\s+", " ");
        if (name.Any(char.IsLower)) return name;

        name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant());
        name = Regex.Replace(name, @"(?<=\s)(Of|And|The|To|For|In)(?=\s)", m => m.Value.ToLowerInvariant());
        name = Regex.Replace(name, @"\bMc([a-z])", m => "Mc" + m.Groups[1].Value.ToUpperInvariant());
        return Regex.Replace(name, @"\b(Abc|Ems|Pud|Rfa|Ncrfa|Sd|Sjc|I{2,3}|Iv|Vi{0,3})\b", m => m.Value.ToUpperInvariant(), RegexOptions.IgnoreCase);
    }
}
