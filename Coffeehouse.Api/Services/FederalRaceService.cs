using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Stores the 2028 federal races (President, U.S. Senate, U.S. House) and their FEC candidates in the database,
/// so they have stable IDs that favorites and candidate links can refer to.
/// </summary>
public class FederalRaceService
{
    private const string Country = "ocd-division/country:us";
    private const string Cycle = "2028";
    private const int MaxPresidentialCandidates = 15;
    private static readonly DateTime GeneralElectionDay = new(2028, 11, 7);

    /// <summary>Office name used for the presidential race.</summary>
    public const string President = "President of the United States";

    // States electing a Class III senator in 2028 (source: unitedstates/congress-legislators).
    // Add a state here if a vacancy puts another seat on the 2028 ballot.
    private static readonly HashSet<string> SenateStates = new()
    {
        "AK", "AL", "AR", "AZ", "CA", "CO", "CT", "FL", "GA", "HI", "IA", "ID", "IL", "IN", "KS", "KY", "LA",
        "MD", "MO", "NC", "ND", "NH", "NV", "NY", "OH", "OK", "OR", "PA", "SC", "SD", "UT", "VT", "WA", "WI"
    };

    private readonly AppDbContext _context;
    private readonly FecCandidateService _fecService;
    private readonly ILogger<FederalRaceService> _logger;

    public FederalRaceService(AppDbContext context, FecCandidateService fecService, ILogger<FederalRaceService> logger)
    {
        _context = context;
        _fecService = fecService;
        _logger = logger;
    }

    /// <summary>
    /// Creates or refreshes the federal races for a state and, when known, a congressional district, for the 2028 general
    /// election and the state's primaries. Elections that aren't stored yet are created.
    /// </summary>
    /// <param name="state">Two-letter state code.</param>
    /// <param name="districtOcdId">OCD ID of the congressional district, or null if unknown.</param>
    public async Task EnsureRacesAsync(string state, string? districtOcdId)
    {
        state = state.ToUpperInvariant();
        var stateName = StateHelper.StateNameToCode.FirstOrDefault(s => s.Value == state).Key;
        if (stateName == null)
        {
            _logger.LogWarning("Skipping federal races for an unrecognized state.");
            return;
        }

        // Call the FEC before taking the gate so a slow response doesn't hold up other ballots.
        var races = new List<(string Office, string OcdId, List<CandidateInfo> Candidates)>();
        if (!StateHelper.Territories.Contains(state))
        {
            races.Add((President, Country, await _fecService.GetPresidentialCandidatesAsync(Cycle)));
        }

        if (SenateStates.Contains(state))
        {
            races.Add((SenateOffice(state), StateHelper.DivisionId(state),
                await _fecService.GetSenateCandidatesAsync(state, Cycle)));
        }

        if (!string.IsNullOrEmpty(districtOcdId))
        {
            var district = districtOcdId[(districtOcdId.LastIndexOf(':') + 1)..];
            // The FEC files single-district states, DC and the territories under district 00.
            var fecDistrict = int.TryParse(district, out _) ? district : "00";
            races.Add((HouseOffice(state, district), districtOcdId,
                await _fecService.GetHouseCandidatesAsync(state, fecDistrict, Cycle)));
        }

        await BallotMatching.WriteGate.WaitAsync();
        try
        {
            await StoreAsync(state, GeneralElectionDay, $"{Cycle} {stateName} General Election", races
                .Select(r => (r.Office, r.OcdId, Shortlist(r.Office, r.Candidates), r.Candidates)));

            foreach (var primary in PrimaryCalendar.Upcoming(state))
            {
                await StoreAsync(state, primary.Date, primary.Name, races
                    .Where(r => r.Office == President ? primary.Presidential : primary.Congressional)
                    .SelectMany(r => PrimaryCalendar.Ballots(primary, r.Office).Select(b =>
                        (b.Office, r.OcdId, Shortlist(r.Office, r.Candidates.Where(c => b.Includes(c.Party))), r.Candidates))));
            }

            await _context.SaveChangesAsync();
        }
        finally
        {
            BallotMatching.WriteGate.Release();
        }
    }

    /// <summary>
    /// Creates or refreshes one election. Each race comes with its candidates and everyone who filed for the office,
    /// which is empty when the FEC couldn't be reached.
    /// </summary>
    private async Task StoreAsync(string state, DateTime date, string name,
        IEnumerable<(string Office, string OcdId, List<CandidateInfo> Candidates, List<CandidateInfo> AllFilings)> races)
    {
        var division = StateHelper.DivisionId(state);
        var election = (await _context.Elections
                .Include(e => e.Contests)
                    .ThenInclude(c => c.Candidates)
                .Where(e => e.ElectionDate == date && (e.OcdId == null || e.OcdId == division))
                .OrderBy(e => e.Id)
                .ToListAsync())
            .FirstOrDefault(e => string.Equals(StateHelper.GetElectionState(e), state, StringComparison.OrdinalIgnoreCase));

        if (election == null)
        {
            // Shared by every voter in the state, so it must not contain anyone's address.
            election = new Election { Name = name, ElectionDate = date, OcdId = division };
            _context.Elections.Add(election);
        }

        foreach (var (office, ocdId, candidates, allFilings) in races)
        {
            var contest = election.Contests.FirstOrDefault(c =>
                string.Equals(c.OcdId, ocdId, StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(c.OfficeName, office, StringComparison.OrdinalIgnoreCase) ||
                 (date == GeneralElectionDay && ocdId.Contains("/cd:"))));
            if (contest == null)
            {
                contest = new Contest { OcdId = ocdId };
                election.Contests.Add(contest);
            }
            contest.OfficeName = office;

            // Once election officials publish the ballot, it replaces the list of everyone who filed.
            if (contest.Source == BallotSources.Google) continue;

            // An empty list usually means the FEC API was unavailable, so keep what is already stored.
            if (allFilings.Count > 0) await SyncCandidatesAsync(contest, candidates);
        }
    }

    /// <summary>Hundreds of people file for President, so each ballot lists only those who have raised the most money.</summary>
    private static List<CandidateInfo> Shortlist(string office, IEnumerable<CandidateInfo> candidates) =>
        (office == President ? candidates.Take(MaxPresidentialCandidates) : candidates).ToList();

    /// <summary>Office name used for a state's U.S. Senate race.</summary>
    public static string SenateOffice(string state) => $"U.S. Senator ({state.ToUpperInvariant()})";

    /// <summary>Office name used for a U.S. House race.</summary>
    public static string HouseOffice(string state, string district) =>
        int.TryParse(district, out _) ? $"Representative in Congress District {district}"
        : state == "PR" ? "Resident Commissioner of Puerto Rico"
        : state == "DC" || StateHelper.Territories.Contains(state) ? "Delegate to the U.S. House of Representatives"
        : "Representative in Congress (At-Large)";

    private async Task SyncCandidatesAsync(Contest contest, List<CandidateInfo> filings)
    {
        var current = new HashSet<Candidate>();
        foreach (var filing in filings.DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            var fecId = string.IsNullOrWhiteSpace(filing.FecCandidateId) ? null : filing.FecCandidateId;
            var candidate = (fecId == null ? null : contest.Candidates.FirstOrDefault(c => c.FecCandidateId == fecId))
                ?? contest.Candidates.FirstOrDefault(c =>
                    (fecId == null || c.FecCandidateId == null) &&
                    string.Equals(c.Name, filing.Name, StringComparison.OrdinalIgnoreCase));
            if (candidate == null)
            {
                candidate = new Candidate();
                contest.Candidates.Add(candidate);
            }

            candidate.FecCandidateId = fecId ?? candidate.FecCandidateId;
            candidate.Name = filing.Name;
            candidate.Party = filing.Party;
            candidate.Bio = filing.Bio;
            if (!string.IsNullOrEmpty(filing.PhotoUrl))
            {
                candidate.PhotoUrl = filing.PhotoUrl;
                candidate.PhotoCredit = filing.PhotoCredit;
                candidate.PhotoSourceUrl = filing.PhotoSourceUrl;
            }
            current.Add(candidate);
        }

        // Drop candidates who are no longer filed, unless a voter has picked them.
        var stale = contest.Candidates.Where(c => c.FecCandidateId != null && !current.Contains(c)).ToList();
        if (stale.Count == 0) return;

        var staleIds = stale.Select(c => c.Id).ToList();
        var pickedIds = await _context.FavoriteCandidates
            .Where(f => staleIds.Contains(f.CandidateId))
            .Select(f => f.CandidateId)
            .ToListAsync();
        _context.Candidates.RemoveRange(stale.Where(c => !pickedIds.Contains(c.Id)));
    }
}
