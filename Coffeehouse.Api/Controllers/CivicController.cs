using System.Security.Claims;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Controllers;

/// <summary>
/// Controller for managing civic data, elections, contests, and candidates.
/// </summary>
[ApiController]
[Route("api/civic")]
public class CivicController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly Services.GeocodioService _civicService;
    private readonly Services.FederalRaceService _federalRaces;
    private readonly ILogger<CivicController> _logger;

    private static string? GetElectionState(Election election) => Services.StateHelper.GetElectionState(election);

    public CivicController(AppDbContext context, Services.GeocodioService civicService, Services.FederalRaceService federalRaces, ILogger<CivicController> logger)
    {
        _context = context;
        _civicService = civicService;
        _federalRaces = federalRaces;
        _logger = logger;
    }

    [HttpGet("elections")]
    public async Task<ActionResult<IEnumerable<Election>>> GetElections([FromQuery] bool includePast = false)
    {
        _logger.LogInformation("Handling GET /api/civic/elections request (includePast: {IncludePast}).", includePast);

        // 1. Get user address (prefer authenticated voter's saved address, fall back to anonymous address).
        // Never fall back to another user's address: the response includes the street and city.
        var username = User.Identity?.IsAuthenticated == true
            ? User.FindFirst(ClaimTypes.Name)?.Value
            : null;
        UserAddress? address = null;
        if (!string.IsNullOrWhiteSpace(username))
        {
            var lower = username.Trim().ToLowerInvariant();
            address = await _context.UserAddresses
                .Where(a => a.Username != null && a.Username.ToLower() == lower)
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync();
        }
        address ??= await _context.UserAddresses
            .Where(a => a.Username == null)
            .OrderByDescending(a => a.Id)
            .FirstOrDefaultAsync();
        var userOcdIds = new List<string>();
        var userState = string.Empty;
        if (address != null)
        {
            var addressString = $"{address.Street}, {address.City}, {address.State} {address.ZipCode}";
            
            // 2. Fetch matching OCD-IDs from Geocodio API
            userOcdIds = await _civicService.GetOcdIdsForAddressAsync(addressString);

            // Determine user state and Congressional District from resolved OCD IDs
            string userCdOcdId = string.Empty;

            foreach (var ocdId in userOcdIds)
            {
                if (ocdId.Contains("/cd:"))
                {
                    userCdOcdId = ocdId;
                    var cdIdx = ocdId.IndexOf("/cd:", StringComparison.OrdinalIgnoreCase);
                    var stIdx = ocdId.IndexOf("state:", StringComparison.OrdinalIgnoreCase);
                    if (cdIdx > stIdx && stIdx >= 0)
                    {
                        userState = ocdId.Substring(stIdx + 6, cdIdx - (stIdx + 6)).Trim().ToUpperInvariant();
                    }
                }
                else if (ocdId.Contains("/state:") && string.IsNullOrEmpty(userState))
                {
                    var stIdx = ocdId.IndexOf("state:", StringComparison.OrdinalIgnoreCase);
                    if (stIdx >= 0 && ocdId.Length >= stIdx + 8)
                    {
                        userState = ocdId.Substring(stIdx + 6, 2).Trim().ToUpperInvariant();
                    }
                }
            }

            if (string.IsNullOrEmpty(userState) && !string.IsNullOrWhiteSpace(address.State))
            {
                userState = address.State.Trim().ToUpperInvariant();
            }

            if (string.IsNullOrEmpty(userState))
            {
                userState = Services.GeocodioService.ExtractStateFromAddress(addressString);
            }

            if (!string.IsNullOrEmpty(userState) && Services.StateHelper.StateNameToCode.TryGetValue(userState, out var mappedCode))
            {
                userState = mappedCode;
            }

            // 3. Store the federal races for this state and district so they have permanent IDs
            if (!string.IsNullOrEmpty(userState))
            {
                try
                {
                    await _federalRaces.EnsureRacesAsync(userState, userCdOcdId);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to refresh federal races for {State}.", userState);
                }
            }
        }

        // 4. Load elections without tracking: the results are tailored to this voter below and must not be saved.
        var query = _context.Elections.AsNoTracking();
        if (!includePast)
        {
            var today = DateTime.Today;
            query = query.Where(e => e.ElectionDate >= today);
        }

        var elections = await query
            .Include(e => e.Contests)
                .ThenInclude(c => c.Candidates)
                    .ThenInclude(c => c.Videos)
            .Include(e => e.Referendums)
            .OrderBy(e => e.ElectionDate)
            .ToListAsync();

        if (address != null)
        {
            // Exclude elections that explicitly belong to other states
            if (!string.IsNullOrEmpty(userState))
            {
                elections = elections.Where(e =>
                {
                    var electionState = GetElectionState(e);
                    return string.IsNullOrEmpty(electionState)
                        || electionState.Equals(userState, StringComparison.OrdinalIgnoreCase);
                }).ToList();
            }

            foreach (var election in elections)
            {
                if (election.Name.Contains("2028") || election.ElectionDate.Year == 2028)
                {
                    // Adapt primary date if user state is known (e.g., OH March 14, WI April 4)
                    if (election.Name.Contains("Primary", StringComparison.OrdinalIgnoreCase))
                    {
                        if (userState == "OH")
                        {
                            election.ElectionDate = new DateTime(2028, 3, 14);
                        }
                        else if (userState == "WI")
                        {
                            election.ElectionDate = new DateTime(2028, 4, 4);
                        }
                    }
                }

                // Strict filter: only keep contests and referendums that explicitly match userOcdIds
                election.Contests = election.Contests
                    .Where(c => !string.IsNullOrEmpty(c.OcdId) && userOcdIds.Contains(c.OcdId))
                    .ToList();

                if (election.Referendums != null)
                {
                    election.Referendums = election.Referendums
                        .Where(r => !string.IsNullOrEmpty(r.OcdId) && userOcdIds.Contains(r.OcdId))
                        .ToList();
                }
            }

            // Only keep elections that have at least one contest or referendum for this user's address
            elections = elections.Where(e => (e.Contests != null && e.Contests.Count > 0) ||
                                             (e.Referendums != null && e.Referendums.Count > 0)).ToList();
        }

        // Merge in local CandidateProfiles data
        var profilesList = await _context.CandidateProfiles.AsNoTracking().Include(p => p.Videos).ToListAsync();
        foreach(var e in elections)
        {
            if (e.Contests == null) continue;
            foreach(var c in e.Contests)
            {
                if (c.Candidates == null) continue;
                foreach(var cand in c.Candidates)
                {
                    if (cand == null) continue;
                    var profile = profilesList.FirstOrDefault(p => string.Equals(p.Name, cand.Name, StringComparison.OrdinalIgnoreCase));
                    if(profile != null)
                    {
                        cand.IsVerified = profile.IsVerified;
                        if(string.IsNullOrEmpty(cand.Bio) && profile.Bio != null) cand.Bio = profile.Bio;
                        if(string.IsNullOrEmpty(cand.CampaignWebsite) && profile.WebsiteUrl != null) cand.CampaignWebsite = profile.WebsiteUrl;
                        if(cand.Videos != null && !cand.Videos.Any() && profile.Videos != null) cand.Videos = profile.Videos;
                    }
                }
            }
        }

        // Dynamically customize polling location label
        foreach (var e in elections)
        {
            if (e.VotingLocationName == "Lincoln Community Center" || string.IsNullOrEmpty(e.VotingLocationName))
            {
                if (address != null && !string.IsNullOrEmpty(address.City))
                {
                    e.VotingLocationName = $"Polling Location for {address.City}, {address.State}";
                    e.VotingLocationAddress = $"Assigned to registered voter address in {address.City}, {address.State}";
                }
                else
                {
                    e.VotingLocationName = "Local Municipal Polling Location";
                }
            }
        }

        return Ok(elections);
    }

    [HttpGet("elections/{id}")]
    public async Task<ActionResult<Election>> GetElection(int id)
    {
        _logger.LogInformation("Handling GET /api/civic/elections/{Id} request.", id);
        var electionsResult = await GetElections();
        var okResult = electionsResult.Result as OkObjectResult;
        if (okResult?.Value is IEnumerable<Election> elections)
        {
            var election = elections.FirstOrDefault(e => e.Id == id);
            if (election != null) return Ok(election);
        }
        return NotFound();
    }

    [HttpGet("elections/{id}/contests")]
    public async Task<ActionResult<IEnumerable<Contest>>> GetContests(int id)
    {
        _logger.LogInformation("Handling GET /api/civic/elections/{Id}/contests request.", id);
        var electionResult = await GetElection(id);
        if (electionResult.Result is OkObjectResult okResult && okResult.Value is Election election)
        {
            return Ok(election.Contests);
        }
        return NotFound();
    }

    [HttpGet("elections/{id}/referendums")]
    public async Task<ActionResult<IEnumerable<Referendum>>> GetReferendums(int id)
    {
        _logger.LogInformation("Handling GET /api/civic/elections/{Id}/referendums request.", id);
        var electionResult = await GetElection(id);
        if (electionResult.Result is OkObjectResult okResult && okResult.Value is Election election)
        {
            return Ok(election.Referendums);
        }
        return NotFound();
    }

    [HttpGet("contests/{contestId}/candidates")]
    public async Task<ActionResult<IEnumerable<Candidate>>> GetCandidates(int contestId)
    {
        _logger.LogInformation("Handling GET /api/civic/contests/{ContestId}/candidates request.", contestId);
        var electionsResult = await GetElections();
        var okResult = electionsResult.Result as OkObjectResult;
        if (okResult?.Value is IEnumerable<Election> elections)
        {
            foreach (var election in elections)
            {
                var contest = election.Contests.FirstOrDefault(c => c.Id == contestId);
                if (contest != null) return Ok(contest.Candidates);
            }
        }
        return NotFound();
    }

    [HttpGet("candidates/{id}")]
    public async Task<ActionResult<Candidate>> GetCandidate(int id, [FromQuery] string? name = null)
    {
        _logger.LogInformation("Handling GET /api/civic/candidates/{Id} request (name: {Name}).", id, name);
        var electionsResult = await GetElections();
        var okResult = electionsResult.Result as OkObjectResult;
        if (okResult?.Value is IEnumerable<Election> elections)
        {
            foreach (var election in elections)
            {
                foreach (var contest in election.Contests)
                {
                    Candidate? candidate = null;
                    if (id > 0)
                    {
                        candidate = contest.Candidates.FirstOrDefault(c => c.Id == id);
                    }
                    if (candidate == null && !string.IsNullOrEmpty(name))
                    {
                        candidate = contest.Candidates.FirstOrDefault(c => 
                            string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                    }
                    if (candidate != null) return Ok(candidate);
                }
            }
        }
        return NotFound();
    }
}
