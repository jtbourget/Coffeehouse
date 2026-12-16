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

    // States electing a Class III senator in 2028 (source: unitedstates/congress-legislators).
    // Add a state here if a vacancy puts another seat on the 2028 ballot.
    private static readonly HashSet<string> SenateStates = new()
    {
        "AK", "AL", "AR", "AZ", "CA", "CO", "CT", "FL", "GA", "HI", "IA", "ID", "IL", "IN", "KS", "KY", "LA",
        "MD", "MO", "NC", "ND", "NH", "NV", "NY", "OH", "OK", "OR", "PA", "SC", "SD", "UT", "VT", "WA", "WI"
    };

    // Ballot requests often arrive together; one at a time keeps them from inserting the same race twice.
    private static readonly SemaphoreSlim Gate = new(1, 1);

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
    /// Creates or refreshes the federal races for a state and, when known, a congressional district.
    /// If the state has no upcoming election, a 2028 general election is created to hold them.
    /// </summary>
    /// <param name="state">Two-letter state code.</param>
    /// <param name="districtOcdId">OCD ID of the congressional district, or null if unknown.</param>
    public async Task EnsureRacesAsync(string state, string? districtOcdId)
    {
        state = state.ToUpperInvariant();
        var stateName = StateHelper.StateNameToCode.FirstOrDefault(s => s.Value == state).Key;
        if (stateName == null)
        {
            _logger.LogWarning("Skipping federal races for unrecognized state '{State}'.", state);
            return;
        }

        // Call the FEC before taking the gate so a slow response doesn't hold up other ballots.
        var races = new List<(string Office, string OcdId, List<CandidateInfo> Candidates)>
        {
            ("President of the United States", Country,
                (await _fecService.GetPresidentialCandidatesAsync(Cycle)).Take(MaxPresidentialCandidates).ToList())
        };

        if (SenateStates.Contains(state))
        {
            races.Add(($"U.S. Senator ({state})", $"{Country}/state:{state.ToLowerInvariant()}",
                await _fecService.GetSenateCandidatesAsync(state, Cycle)));
        }

        if (!string.IsNullOrEmpty(districtOcdId))
        {
            var district = districtOcdId[(districtOcdId.LastIndexOf(':') + 1)..];
            races.Add(($"Representative in Congress District {district}", districtOcdId,
                await _fecService.GetHouseCandidatesAsync(state, district, Cycle)));
        }

        await Gate.WaitAsync();
        try
        {
            var today = DateTime.Today;
            var elections = (await _context.Elections
                    .Include(e => e.Contests)
                        .ThenInclude(c => c.Candidates)
                    .Where(e => e.ElectionDate >= today)
                    .ToListAsync())
                .Where(e => string.Equals(StateHelper.GetElectionState(e), state, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (elections.Count == 0)
            {
                // Shared by every voter in the state, so it must not contain anyone's address.
                var election = new Election
                {
                    Name = $"{Cycle} {stateName} General Election",
                    ElectionDate = new DateTime(2028, 11, 7)
                };
                _context.Elections.Add(election);
                elections.Add(election);
            }

            foreach (var election in elections.Where(e => e.ElectionDate.Year == 2028))
            {
                foreach (var (office, ocdId, candidates) in races)
                {
                    var contest = election.Contests.FirstOrDefault(c =>
                        string.Equals(c.OcdId, ocdId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(c.OfficeName, office, StringComparison.OrdinalIgnoreCase));
                    if (contest == null)
                    {
                        contest = new Contest { OfficeName = office, OcdId = ocdId };
                        election.Contests.Add(contest);
                    }

                    await SyncCandidatesAsync(contest, candidates);
                }
            }

            await _context.SaveChangesAsync();
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task SyncCandidatesAsync(Contest contest, List<CandidateInfo> filings)
    {
        // An empty list usually means the FEC API was unavailable, so keep what is already stored.
        if (filings.Count == 0) return;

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
