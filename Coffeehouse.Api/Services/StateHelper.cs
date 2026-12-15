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
            { "Wisconsin", "WI" }, { "Wyoming", "WY" }, { "District of Columbia", "DC" }, { "Puerto Rico", "PR" }
        };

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
        if (election.Contests != null && election.Contests.Count > 0)
        {
            foreach (var contest in election.Contests)
            {
                if (!string.IsNullOrEmpty(contest.OcdId))
                {
                    var stIdx = contest.OcdId.IndexOf("/state:", StringComparison.OrdinalIgnoreCase);
                    if (stIdx >= 0)
                    {
                        var afterState = contest.OcdId.Substring(stIdx + 7);
                        var slashIdx = afterState.IndexOf('/');
                        var stateCode = slashIdx >= 0 ? afterState.Substring(0, slashIdx) : afterState;
                        if (!string.IsNullOrWhiteSpace(stateCode))
                        {
                            return stateCode.Trim().ToUpperInvariant();
                        }
                    }
                }
            }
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
