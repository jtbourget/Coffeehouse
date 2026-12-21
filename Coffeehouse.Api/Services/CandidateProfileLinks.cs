using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Models;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Decides which candidate profile belongs to a candidate on a ballot. Many candidates share a name, so a profile only
/// belongs to a ballot candidate with the same name in the same district, or with the FEC ID the profile was verified with.
/// </summary>
public static class CandidateProfileLinks
{
    /// <summary>Returns true if the profile is for that candidate in a race for the area <paramref name="contestOcdId"/>.</summary>
    public static bool IsFor(CandidateProfile profile, Candidate candidate, string? contestOcdId)
    {
        if (NormalizeName(profile.Name) != NormalizeName(candidate.Name) || NormalizeName(profile.Name) == "") return false;
        if (!string.IsNullOrWhiteSpace(contestOcdId) && string.Equals(profile.OcdId.Trim(), contestOcdId.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        // A federal candidate keeps their FEC ID when they run for a different seat or in a primary.
        return profile.IsVerified && !string.IsNullOrWhiteSpace(candidate.FecCandidateId)
            && string.Equals(profile.VerificationFilingId?.Trim(), candidate.FecCandidateId.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns the verified profile for a ballot candidate, or null. Unverified profiles never show on a ballot.</summary>
    public static CandidateProfile? FindVerified(IEnumerable<CandidateProfile> profiles, Candidate candidate, string? contestOcdId) =>
        profiles.Where(p => p.IsVerified && IsFor(p, candidate, contestOcdId))
            .OrderByDescending(p => p.VerifiedAt ?? p.CreatedAt)
            .FirstOrDefault();

    /// <summary>"José  O'Neil-Smith, Jr." becomes "jose o neil smith jr", so spacing, case, accents and punctuation don't matter.</summary>
    public static string NormalizeName(string? name)
    {
        var plain = new StringBuilder();
        foreach (var c in (name ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        }
        return Regex.Replace(plain.ToString(), @"[^\p{L}\p{Nd}]+", " ").Trim();
    }
}
