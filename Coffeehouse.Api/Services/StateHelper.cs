using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Shared helper for normalizing US state names/codes and inferring which state an <see cref="Election"/> belongs to.
/// </summary>
public static class StateHelper
{
    /// <summary>
    /// Mapping of full US state/territory names to two-letter postal abbreviations.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> StateNameToCode =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Alabama", "AL" }, { "Alaska", "AK" }, { "Arizona", "AZ" }, { "Arkansas", "AR" },
            { "California", "CA" }, { "Colorado", "CO" }, { "Connecticut", "CT" }, { "Delaware", "DE" },
            { "Florida", "FL" }, { "Georgia", "GA" }, { "Hawaii", "HI" }, { "Idaho", "ID" },
            { "Illinois", "IL" }, { "Indiana", "IN" }, { "Iowa", "IA" }, { "Kansas", "KS" },
            { "Kentucky", "KY" }, { "Louisiana", "LA" }, { "Maine", "ME" }, { "Maryland", "MD" },
            { "Massachusetts", "MA" }, { "Michigan", "MI" }, { "Minnesota", "MN" }, { "Mississippi", "MS" },
            { "Missouri", "MO" }, { "Montana", "MT" }, { "Nebraska", "NE" }, { "Nevada", "NV" },
            { "New Hampshire", "NH" }, { "New Jersey", "NJ" }, { "New Mexico", "NM" }, { "New York", "NY" },
            { "North Carolina", "NC" }, { "North Dakota", "ND" }, { "Ohio", "OH" }, { "Oklahoma", "OK" },
            { "Oregon", "OR" }, { "Pennsylvania", "PA" }, { "Rhode Island", "RI" }, { "South Carolina", "SC" },
            { "South Dakota", "SD" }, { "Tennessee", "TN" }, { "Texas", "TX" }, { "Utah", "UT" },
            { "Vermont", "VT" }, { "Virginia", "VA" }, { "Washington", "WA" }, { "West Virginia", "WV" },
            { "Wisconsin", "WI" }, { "Wyoming", "WY" }, { "District of Columbia", "DC" }, { "Puerto Rico", "PR" },
            { "Guam", "GU" }, { "U.S. Virgin Islands", "VI" }, { "Virgin Islands", "VI" }, { "American Samoa", "AS" },
            { "Northern Mariana Islands", "MP" }
        };

    /// <summary>Territories elect a House delegate but do not vote for President.</summary>
    public static readonly IReadOnlySet<string> Territories = new HashSet<string> { "PR", "GU", "VI", "AS", "MP" };

    /// <summary>Returns the OCD ID of a state, DC or a territory.</summary>
    public static string DivisionId(string code)
    {
        var upper = code.ToUpperInvariant();
        var type = upper == "DC" ? "district" : Territories.Contains(upper) ? "territory" : "state";
        return $"ocd-division/country:us/{type}:{upper.ToLowerInvariant()}";
    }

    /// <summary>Returns the two-letter code of the state, district or territory in an OCD ID, or null for a nationwide one.</summary>
    public static string? FromOcdId(string? ocdId)
    {
        var match = Regex.Match(ocdId ?? string.Empty, "^ocd-division/country:us/(?:state|district|territory):([a-z]{2})(?:/|$)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
    }

    /// <summary>
    /// Normalizes a state name or postal abbreviation to an uppercase two-letter code when recognized.
    /// </summary>
    public static string? NormalizeStateCode(string? state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        var trimmed = state.Trim().ToUpperInvariant();
        return StateNameToCode.TryGetValue(trimmed, out var mapped) ? mapped : trimmed;
    }

    /// <summary>
    /// Attempts to infer the two-letter state code for an election from contest OCD-IDs or election title.
    /// </summary>
    public static string? GetElectionState(Election election)
    {
        var fromDivision = (election.Contests ?? new()).Select(c => c.OcdId)
            .Concat((election.Referendums ?? new()).Select(r => r.OcdId))
            .Prepend(election.OcdId)
            .Select(FromOcdId)
            .FirstOrDefault(code => code != null);
        if (fromDivision != null)
        {
            return fromDivision;
        }

        if (!string.IsNullOrEmpty(election.Name))
        {
            // Longest names first, so "West Virginia" is not matched as "Virginia".
            foreach (var kvp in StateNameToCode.OrderByDescending(s => s.Key.Length))
            {
                if (Regex.IsMatch(election.Name, $@"\b{Regex.Escape(kvp.Key)}\b", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(election.Name, $@"\b{Regex.Escape(kvp.Value)}\b"))
                {
                    return kvp.Value;
                }
            }
        }

        return null;
    }
}
