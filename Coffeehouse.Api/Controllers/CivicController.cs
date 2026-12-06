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
    private readonly Services.FecCandidateService _fecService;
    private readonly ILogger<CivicController> _logger;

    private static readonly Dictionary<string, string> StateNameToCode = new(StringComparer.OrdinalIgnoreCase)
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

    private static string? GetElectionState(Election election)
    {
        // 1. Check existing contests for state OCD-ID (e.g. ocd-division/country:us/state:al)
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

        // 2. Check election name for state full name (case-insensitive) or state code (case-sensitive)
        if (!string.IsNullOrEmpty(election.Name))
        {
            foreach (var kvp in StateNameToCode)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(election.Name, $@"\b{System.Text.RegularExpressions.Regex.Escape(kvp.Key)}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
                    System.Text.RegularExpressions.Regex.IsMatch(election.Name, $@"\b{System.Text.RegularExpressions.Regex.Escape(kvp.Value)}\b"))
                {
                    return kvp.Value;
                }
            }
        }

        return null;
    }

    public CivicController(AppDbContext context, Services.GeocodioService civicService, Services.FecCandidateService fecService, ILogger<CivicController> logger)
    {
        _context = context;
        _civicService = civicService;
        _fecService = fecService;
        _logger = logger;
    }

    [HttpGet("elections")]
    public async Task<ActionResult<IEnumerable<Election>>> GetElections([FromQuery] bool includePast = false)
    {
        _logger.LogInformation("Handling GET /api/civic/elections request (includePast: {IncludePast}).", includePast);
        var query = _context.Elections.AsQueryable();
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

        // 1. Get user address (prefer authenticated voter's saved address, fall back to anonymous address)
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
            .FirstOrDefaultAsync()
            ?? await _context.UserAddresses.OrderByDescending(a => a.Id).FirstOrDefaultAsync();
        if (address != null)
        {
            var addressString = $"{address.Street}, {address.City}, {address.State} {address.ZipCode}";
            
            // 2. Fetch matching OCD-IDs from Geocodio API
            var userOcdIds = await _civicService.GetOcdIdsForAddressAsync(addressString);

            // Determine user state and Congressional District from resolved OCD IDs
            string userState = string.Empty;
            string userCdOcdId = string.Empty;
            string userDistrict = string.Empty;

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
                        userDistrict = ocdId.Substring(cdIdx + 4).Trim();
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

            if (!string.IsNullOrEmpty(userState) && StateNameToCode.TryGetValue(userState, out var mappedCode))
            {
                userState = mappedCode;
            }

            // Exclude elections that explicitly belong to other states
            if (!string.IsNullOrEmpty(userState))
            {
                elections = elections.Where(e =>
                {
                    var electionState = GetElectionState(e);
                    if (!string.IsNullOrEmpty(electionState))
                    {
                        return electionState.Equals(userState, StringComparison.OrdinalIgnoreCase);
                    }
                    return true;
                }).ToList();

                // If user's state has no upcoming election in the database, synthesize a state general election for 2028
                if (elections.Count == 0)
                {
                    var stateFullName = StateNameToCode.FirstOrDefault(x => x.Value.Equals(userState, StringComparison.OrdinalIgnoreCase)).Key ?? userState;
                    var dynamicElection = new Election
                    {
                        Name = $"2028 {stateFullName} General Election",
                        ElectionDate = new DateTime(2028, 11, 7),
                        VotingLocationName = $"Polling Location for {address.City}, {address.State}",
                        VotingLocationAddress = $"{address.Street}, {address.City}, {address.State} {address.ZipCode}",
                        Contests = new List<Contest>()
                    };
                    elections.Add(dynamicElection);
                }
            }

            // 3. Ensure federal contests exist for the user's actual state and district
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

                    // Ensure President contest exists
                    if (!election.Contests.Any(c => c.OcdId == "ocd-division/country:us"))
                    {
                        election.Contests.Add(new Contest
                        {
                            OfficeName = "President of the United States",
                            OcdId = "ocd-division/country:us",
                            Candidates = new List<Candidate>()
                        });
                    }

                    // Ensure U.S. Senate contest for user's state exists
                    if (!string.IsNullOrEmpty(userState))
                    {
                        var senateOcd = $"ocd-division/country:us/state:{userState.ToLowerInvariant()}";
                        if (!election.Contests.Any(c => c.OcdId == senateOcd && c.OfficeName.Contains("Senator")))
                        {
                            election.Contests.Add(new Contest
                            {
                                OfficeName = $"U.S. Senator ({userState})",
                                OcdId = senateOcd,
                                Candidates = new List<Candidate>()
                            });
                        }
                    }

                    // Ensure Representative in Congress for user's district exists
                    if (!string.IsNullOrEmpty(userCdOcdId))
                    {
                        if (!election.Contests.Any(c => c.OcdId == userCdOcdId))
                        {
                            election.Contests.Add(new Contest
                            {
                                OfficeName = $"Representative in Congress District {userDistrict}",
                                OcdId = userCdOcdId,
                                Candidates = new List<Candidate>()
                            });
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

        // 4. Enrich federal congressional contests with real-time FEC candidate filings
        foreach (var election in elections)
        {
            if (election.Contests == null) continue;
            foreach (var contest in election.Contests)
            {
                if (string.IsNullOrEmpty(contest.OcdId)) continue;

                // Congressional District contest: e.g. "ocd-division/country:us/state:wi/cd:1"
                if (contest.OcdId.Contains("/cd:"))
                {
                    var cdIndex = contest.OcdId.IndexOf("/cd:", StringComparison.OrdinalIgnoreCase);
                    var stateIndex = contest.OcdId.IndexOf("state:", StringComparison.OrdinalIgnoreCase);
                    if (cdIndex > stateIndex && stateIndex >= 0)
                    {
                        var state = contest.OcdId.Substring(stateIndex + 6, cdIndex - (stateIndex + 6)).Trim().ToUpperInvariant();
                        var district = contest.OcdId.Substring(cdIndex + 4).Trim();
                        var year = election.ElectionDate.Year >= 2026 ? election.ElectionDate.Year.ToString() : "2026";

                        try
                        {
                            var fecCandidates = await _fecService.GetHouseCandidatesAsync(state, district, year);
                            if (fecCandidates != null && fecCandidates.Count > 0)
                            {
                                foreach (var fec in fecCandidates)
                                {
                                    var existing = contest.Candidates.FirstOrDefault(c => 
                                        string.Equals(c.Name, fec.Name, StringComparison.OrdinalIgnoreCase));

                                    if (existing == null)
                                    {
                                        contest.Candidates.Add(new Candidate
                                        {
                                            Name = fec.Name,
                                            Party = fec.Party,
                                            PhotoUrl = fec.PhotoUrl,
                                            Bio = fec.Bio
                                        });
                                    }
                                    else
                                    {
                                        if (string.IsNullOrEmpty(existing.PhotoUrl) && !string.IsNullOrEmpty(fec.PhotoUrl))
                                        {
                                            existing.PhotoUrl = fec.PhotoUrl;
                                        }
                                        if (string.IsNullOrEmpty(existing.Bio))
                                        {
                                            existing.Bio = fec.Bio;
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to dynamically enrich House candidates for {State}-{District}", state, district);
                        }
                    }
                }
                // Presidential contest: e.g. "ocd-division/country:us"
                else if (contest.OfficeName.Contains("President", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var fecPres = await _fecService.GetPresidentialCandidatesAsync("2028");
                        if (fecPres != null && fecPres.Count > 0)
                        {
                            foreach (var fec in fecPres.Take(15))
                            {
                                var existing = contest.Candidates.FirstOrDefault(c => 
                                    string.Equals(c.Name, fec.Name, StringComparison.OrdinalIgnoreCase));
                                if (existing == null)
                                {
                                    contest.Candidates.Add(new Candidate
                                    {
                                        Name = fec.Name,
                                        Party = fec.Party,
                                        PhotoUrl = fec.PhotoUrl,
                                        Bio = fec.Bio
                                    });
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to dynamically enrich Presidential candidates");
                    }
                }
                // U.S. Senate contest: e.g. "ocd-division/country:us/state:wi"
                else if (contest.OfficeName.Contains("Senate", StringComparison.OrdinalIgnoreCase) || 
                         contest.OfficeName.Contains("Senator", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var state = "WI";
                        var stateIndex = contest.OcdId.IndexOf("state:", StringComparison.OrdinalIgnoreCase);
                        if (stateIndex >= 0 && contest.OcdId.Length >= stateIndex + 8)
                        {
                            state = contest.OcdId.Substring(stateIndex + 6, 2).ToUpperInvariant();
                        }
                        var fecSenate = await _fecService.GetSenateCandidatesAsync(state, "2028");
                        if (fecSenate == null || fecSenate.Count == 0)
                        {
                            fecSenate = await _fecService.GetSenateCandidatesAsync(state, "2026");
                        }
                        if (fecSenate != null && fecSenate.Count > 0)
                        {
                            foreach (var fec in fecSenate)
                            {
                                var existing = contest.Candidates.FirstOrDefault(c => 
                                    string.Equals(c.Name, fec.Name, StringComparison.OrdinalIgnoreCase));
                                if (existing == null)
                                {
                                    contest.Candidates.Add(new Candidate
                                    {
                                        Name = fec.Name,
                                        Party = fec.Party,
                                        PhotoUrl = fec.PhotoUrl,
                                        Bio = fec.Bio
                                    });
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to dynamically enrich Senate candidates");
                    }
                }
            }
        }

        // Merge in local CandidateProfiles data
        var profilesList = await _context.CandidateProfiles.Include(p => p.Videos).ToListAsync();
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

        // Assign unique, non-zero IDs to dynamically generated elections, contests, and candidates
        int nextSyntheticElectionId = 500;
        foreach (var e in elections)
        {
            if (e.Id <= 0)
            {
                e.Id = nextSyntheticElectionId++;
            }
        }

        int nextSyntheticContestId = 2000;
        foreach (var e in elections)
        {
            if (e.Contests == null) continue;
            foreach (var c in e.Contests)
            {
                if (c.Id <= 0)
                {
                    c.Id = nextSyntheticContestId++;
                }
                c.ElectionId = e.Id;
            }
        }

        int nextSyntheticRefId = 3000;
        foreach (var e in elections)
        {
            if (e.Referendums == null) continue;
            foreach (var r in e.Referendums)
            {
                if (r.Id <= 0)
                {
                    r.Id = nextSyntheticRefId++;
                }
                r.ElectionId = e.Id;
            }
        }

        int nextSyntheticId = 10000;
        foreach (var e in elections)
        {
            if (e.Contests == null) continue;
            foreach (var c in e.Contests)
            {
                if (c.Candidates == null) continue;
                foreach (var cand in c.Candidates)
                {
                    if (cand.Id <= 0)
                    {
                        cand.Id = nextSyntheticId++;
                    }
                    cand.ContestId = c.Id;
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
