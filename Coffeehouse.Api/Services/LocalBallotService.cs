using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Stores the local races and ballot questions that states publish for a voter's local areas, so they have permanent IDs. They are shared by every voter in the area.
/// </summary>
public class LocalBallotService
{
    private readonly AppDbContext _context;
    private readonly IEnumerable<ILocalElectionSource> _sources;
    private readonly IEnumerable<IAddressBallotSource> _addressSources;

    public LocalBallotService(AppDbContext context, IEnumerable<ILocalElectionSource> sources,
        IEnumerable<IAddressBallotSource>? addressSources = null)
    {
        _context = context;
        _sources = sources;
        _addressSources = addressSources ?? [];
    }

    /// <param name="areaIds">The voter's areas. Those from <see cref="LocalAreas"/> are used, and the state's own and legislative OCD IDs.</param>
    /// <param name="today">Date to look ahead from; today if not given.</param>
    /// <param name="address">The voter's address, for states whose ballots are looked up by address.</param>
    /// <returns>Areas to add to the voter's, such as the one their state gives to everyone with the same ballot.</returns>
    public async Task<List<string>> EnsureBallotAsync(IEnumerable<string> areaIds, DateTime? today = null, UserAddress? address = null)
    {
        var ids = areaIds.ToList();
        var day = today ?? DateTime.Today;
        foreach (var source in _sources)
        {
            // Statewide and legislative races count too, so a voter whose address is too vague for local districts gets them.
            var areas = ids.Where(id => LocalAreas.IsIn(id, source.State) || LocalAreas.IsStateOrLegislativeDistrict(id, source.State)).ToHashSet();
            if (areas.Count == 0) continue;

            foreach (var published in await source.GetUpcomingAsync(day))
            {
                await StoreGatedAsync(source.State, source.Source, published, areas);
            }
        }

        var added = new List<string>();
        if (address == null) return added;
        foreach (var source in _addressSources)
        {
            // Only addresses in the state are sent to it.
            var stateAreas = ids.Where(id => LocalAreas.IsStateOrLegislativeDistrict(id, source.State)).ToList();
            if (stateAreas.Count == 0) continue;
            if (await source.GetForAddressAsync(address, day) is not { } ballot) continue;

            added.Add(ballot.AreaId);
            var areas = stateAreas.Append(ballot.AreaId).ToHashSet();
            foreach (var published in ballot.Elections)
            {
                await StoreGatedAsync(source.State, source.Source, published, areas);
            }
        }
        return added;
    }

    private async Task StoreGatedAsync(string state, string source, LocalElection published, HashSet<string> areas)
    {
        await BallotMatching.WriteGate.WaitAsync();
        try
        {
            await StoreAsync(state, source, published, areas);
        }
        finally
        {
            BallotMatching.WriteGate.Release();
        }
    }

    private async Task StoreAsync(string state, string source, LocalElection published, HashSet<string> areas)
    {
        var races = published.Races.Where(r => areas.Contains(r.AreaId)).ToList();
        var questions = published.Questions.Where(q => areas.Contains(q.AreaId)).ToList();

        var division = StateHelper.DivisionId(state);
        var election = await _context.Elections
            .Include(e => e.Contests.Where(c => areas.Contains(c.OcdId))).ThenInclude(c => c.Candidates)
            .Include(e => e.Referendums.Where(r => areas.Contains(r.OcdId)))
            .Where(e => e.ElectionDate == published.Date && e.OcdId == division)
            .OrderBy(e => e.Id)
            .AsSplitQuery()
            .FirstOrDefaultAsync();
        if (election == null)
        {
            if (races.Count == 0 && questions.Count == 0) return;
            election = new Election { Name = published.Name, ElectionDate = published.Date, OcdId = division };
            _context.Elections.Add(election);
        }

        var current = new HashSet<object>();
        foreach (var race in races)
        {
            var contest = election.Contests.FirstOrDefault(c => c.OcdId == race.AreaId && c.OfficeName == Limit(race.Office, 200));
            var candidates = race.Candidates.Select(c => new Candidate { Name = Limit(c.Name, 200), Party = Limit(c.Party, 100) }).ToList();
            if (contest == null)
            {
                // A statewide race can also be on the hand-checked list, which is kept.
                var probe = new Contest { OfficeName = Limit(race.Office, 200), OcdId = race.AreaId, Source = source,
                    Candidates = candidates.Select(c => new Candidate { Name = c.Name, Party = c.Party }).ToList() };
                if (election.Contests.Any(c => c.Source != source && BallotMatching.SameContest(c, probe))) continue;
                contest = new Contest { OfficeName = Limit(race.Office, 200), OcdId = race.AreaId, Source = source };
                election.Contests.Add(contest);
            }
            await BallotMatching.SyncCandidatesAsync(_context, contest, candidates, removePicked: true);
            current.Add(contest);
        }
        foreach (var question in questions)
        {
            var title = Limit(question.Title, 200);
            var referendum = election.Referendums.FirstOrDefault(r => r.OcdId == question.AreaId && r.Title == title);
            if (referendum == null)
            {
                referendum = new Referendum { Title = title, OcdId = question.AreaId, Source = source };
                election.Referendums.Add(referendum);
            }
            referendum.Description = Limit(question.Text, 2000);
            referendum.SourceUrl = question.SourceUrl;
            current.Add(referendum);
        }

        // States correct their lists until Election Day, so remove what it no longer lists.
        foreach (var contest in election.Contests.Where(c => c.Source == source && areas.Contains(c.OcdId) && !current.Contains(c)).ToList())
        {
            _context.FavoriteCandidates.RemoveRange(_context.FavoriteCandidates.Where(f => f.ContestId == contest.Id));
            _context.Contests.Remove(contest);
        }
        _context.Referendums.RemoveRange(election.Referendums
            .Where(r => r.Source == source && areas.Contains(r.OcdId) && !current.Contains(r)).ToList());

        await _context.SaveChangesAsync();
    }

    private static string Limit(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";
}
