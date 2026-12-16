using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Recognizes the same race or person when sources word them differently, and updates stored candidates.
/// </summary>
public static class BallotMatching
{
    private static readonly HashSet<string> OfficeFiller = new() { "of", "the", "for", "state" };
    private static readonly HashSet<string> NameFiller = new() { "jr", "sr", "ii", "iii", "iv", "dr" };

    /// <summary>Serializes writes to shared ballots, so simultaneous requests don't store a race twice.</summary>
    public static readonly SemaphoreSlim WriteGate = new(1, 1);

    /// <summary>Returns true if both names have the same first and last name.</summary>
    public static bool SamePerson(string a, string b)
    {
        // Presidential tickets list the running mate after a slash.
        var x = Words(a.Split('/')[0]).Where(w => !NameFiller.Contains(w)).ToList();
        var y = Words(b.Split('/')[0]).Where(w => !NameFiller.Contains(w)).ToList();
        return x.Count > 0 && y.Count > 0 && x[0] == y[0] && x[^1] == y[^1];
    }

    /// <summary>Returns true if both contests are the same race for the same area.</summary>
    public static bool SameContest(Contest a, Contest b)
    {
        if (!string.Equals(a.OcdId, b.OcdId, StringComparison.OrdinalIgnoreCase)) return false;
        return OfficeWords(a).SetEquals(OfficeWords(b))
            || (a.Source != b.Source && a.Candidates.Any(x => b.Candidates.Any(y => SamePerson(x.Name, y.Name))));
    }

    /// <summary>Returns true for the President, U.S. Senate and U.S. House races that come from the FEC.</summary>
    public static bool IsFederal(Contest contest) =>
        contest.OfficeName.StartsWith(FederalRaceService.President, StringComparison.Ordinal)
        || contest.OfficeName.StartsWith("U.S. Senator (", StringComparison.Ordinal)
        || contest.OcdId.Contains("/cd:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Makes the stored candidates match the given list, keeping the IDs of people already stored.
    /// Anyone missing from the list is removed, unless a voter picked them and <paramref name="removePicked"/> is false.
    /// </summary>
    public static async Task SyncCandidatesAsync(AppDbContext context, Contest contest, IEnumerable<Candidate> incoming, bool removePicked)
    {
        var current = new HashSet<Candidate>();
        foreach (var update in incoming)
        {
            var stored = contest.Candidates.FirstOrDefault(c => !current.Contains(c) && SamePerson(c.Name, update.Name));
            if (stored == null)
            {
                stored = new Candidate();
                contest.Candidates.Add(stored);
            }

            stored.Name = update.Name;
            if (update.Party.Length > 0) stored.Party = update.Party;
            if (update.PhotoUrl.Length > 0)
            {
                stored.PhotoUrl = update.PhotoUrl;
                stored.PhotoCredit = update.PhotoCredit;
                stored.PhotoSourceUrl = update.PhotoSourceUrl;
            }
            if (update.CampaignWebsite.Length > 0) stored.CampaignWebsite = update.CampaignWebsite;
            if (update.Bio.Length > 0) stored.Bio = update.Bio;
            current.Add(stored);
        }

        var stale = contest.Candidates.Where(c => !current.Contains(c)).ToList();
        if (stale.Count == 0) return;

        var staleIds = stale.Select(c => c.Id).ToList();
        var picks = await context.FavoriteCandidates.Where(f => staleIds.Contains(f.CandidateId)).ToListAsync();
        if (removePicked)
        {
            context.FavoriteCandidates.RemoveRange(picks);
        }
        else
        {
            stale.RemoveAll(c => picks.Any(p => p.CandidateId == c.Id));
        }
        context.Candidates.RemoveRange(stale);
    }

    private static HashSet<string> OfficeWords(Contest contest) =>
        Words(contest.OfficeName).Where(w => !OfficeFiller.Contains(w)).ToHashSet();

    private static IEnumerable<string> Words(string text)
    {
        var plain = string.Concat(text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        return Regex.Matches(plain.Replace("'", "").Replace("’", "").ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(m => m.Value);
    }
}
