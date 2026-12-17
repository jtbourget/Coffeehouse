using System.Text.Json;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Data;

/// <summary>
/// Stores the statewide races and measures in BallotData/VerifiedBallots.json, each checked by hand against the source
/// listed with it. They cover elections that are too far away for Google to list yet.
/// </summary>
public static class VerifiedBallotSeeder
{
    private record VerifiedElection(string State, string Name, DateTime Date, List<VerifiedContest>? Contests, List<VerifiedReferendum>? Referendums);
    private record VerifiedContest(string Office, List<VerifiedCandidate>? Candidates);
    private record VerifiedCandidate(string Name, string? Party, string? Bio, string? Website,
        string? PhotoUrl, string? PhotoCredit, string? PhotoSourceUrl);
    private record VerifiedReferendum(string Title, string Description, string SourceUrl);

    /// <summary>
    /// Adds and updates the listed races and measures. Upcoming hand-entered ones that are no longer listed are removed,
    /// along with picks of candidates who are no longer running.
    /// </summary>
    public static async Task SeedAsync(AppDbContext context)
    {
        using var stream = typeof(VerifiedBallotSeeder).Assembly.GetManifestResourceStream("VerifiedBallots.json")!;
        var listed = await JsonSerializer.DeserializeAsync<List<VerifiedElection>>(stream, JsonSerializerOptions.Web) ?? new();

        var elections = await context.Elections
            .Include(e => e.Contests).ThenInclude(c => c.Candidates)
            .Include(e => e.Referendums)
            .Where(e => e.ElectionDate >= DateTime.Today)
            .OrderBy(e => e.Id)
            .AsSplitQuery()
            .ToListAsync();
        foreach (var election in elections.Where(e => e.OcdId == null))
        {
            // Older entries don't say which state they belong to; ballots are looked up by it.
            if (StateHelper.GetElectionState(election) is { } state) election.OcdId = StateHelper.DivisionId(state);
        }
        var current = new HashSet<object>();

        foreach (var entry in listed.Where(e => e.Date >= DateTime.Today))
        {
            var election = elections.FirstOrDefault(e => e.ElectionDate == entry.Date && StateHelper.GetElectionState(e) == entry.State);
            if (election == null)
            {
                election = new Election { Name = entry.Name, ElectionDate = entry.Date, OcdId = StateHelper.DivisionId(entry.State) };
                context.Elections.Add(election);
                elections.Add(election);
            }
            if (election.ExternalId == null) election.Name = entry.Name;

            foreach (var item in entry.Contests ?? new())
            {
                var incoming = new Contest
                {
                    OfficeName = item.Office,
                    OcdId = StateHelper.DivisionId(entry.State),
                    Source = BallotSources.Verified,
                    Candidates = (item.Candidates ?? new())
                        .Select(c => new Candidate
                        {
                            Name = c.Name,
                            Party = c.Party ?? "",
                            Bio = c.Bio ?? "",
                            CampaignWebsite = c.Website ?? "",
                            PhotoUrl = c.PhotoUrl ?? "",
                            PhotoCredit = c.PhotoCredit ?? "",
                            PhotoSourceUrl = c.PhotoSourceUrl ?? ""
                        })
                        .ToList()
                };

                var stored = election.Contests.FirstOrDefault(c => BallotMatching.SameContest(c, incoming));
                if (stored == null)
                {
                    election.Contests.Add(incoming);
                    stored = incoming;
                }
                else if (stored.Source != BallotSources.Google)
                {
                    stored.OfficeName = incoming.OfficeName;
                    stored.Source = BallotSources.Verified;
                    await BallotMatching.SyncCandidatesAsync(context, stored, incoming.Candidates, removePicked: true);
                }
                current.Add(stored);
            }

            // The published ballot has the final list of statewide measures.
            var ocdId = StateHelper.DivisionId(entry.State);
            if (election.Referendums.Any(r => r.Source == BallotSources.Google && r.OcdId == ocdId)) continue;

            foreach (var item in entry.Referendums ?? new())
            {
                var stored = election.Referendums.FirstOrDefault(r => r.Title == item.Title && r.OcdId == ocdId);
                if (stored == null)
                {
                    stored = new Referendum { Title = item.Title, OcdId = ocdId };
                    election.Referendums.Add(stored);
                }
                stored.Description = item.Description;
                stored.SourceUrl = item.SourceUrl;
                stored.Source = BallotSources.Verified;
                current.Add(stored);
            }
        }

        foreach (var election in elections)
        {
            foreach (var contest in election.Contests
                .Where(c => !BallotSources.Published.Contains(c.Source) && !current.Contains(c)
                    && (c.Source == BallotSources.Verified || !BallotMatching.IsFederal(c) || IsMovedPrimary(election, c)))
                .ToList())
            {
                context.FavoriteCandidates.RemoveRange(context.FavoriteCandidates.Where(f => f.ContestId == contest.Id));
                election.Contests.Remove(contest);
                context.Contests.Remove(contest);
            }
            foreach (var referendum in election.Referendums.Where(r => !BallotSources.Published.Contains(r.Source) && !current.Contains(r)).ToList())
            {
                election.Referendums.Remove(referendum);
                context.Referendums.Remove(referendum);
            }
            if (election.ExternalId == null && election.Contests.Count == 0 && election.Referendums.Count == 0)
            {
                context.Elections.Remove(election);
            }
        }

        await context.SaveChangesAsync();
    }

    /// <summary>Returns true for a federal primary stored under a date that is no longer in the calendar.</summary>
    private static bool IsMovedPrimary(Election election, Contest contest) =>
        contest.OfficeName.EndsWith("primary)", StringComparison.Ordinal)
        && !PrimaryCalendar.Includes(StateHelper.GetElectionState(election), election.ElectionDate);
}
