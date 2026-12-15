using Coffeehouse.Api.Data;
using Coffeehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coffeehouse.Api.Controllers;

/// <summary>
/// Controller for querying declared and upcoming federal candidates (President, U.S. Senate, U.S. House)
/// directly from the official, free Federal Election Commission (FEC) API.
/// </summary>
[ApiController]
[Route("api/candidates/federal")]
public class FederalCandidatesController : ControllerBase
{
    private readonly FecCandidateService _fecService;
    private readonly AppDbContext _context;
    private readonly ILogger<FederalCandidatesController> _logger;

    public FederalCandidatesController(FecCandidateService fecService, AppDbContext context, ILogger<FederalCandidatesController> logger)
    {
        _fecService = fecService;
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// Gets all declared candidates filed with the FEC for a specific U.S. House district.
    /// </summary>
    /// <param name="state">Two-letter state postal abbreviation (e.g. "WI").</param>
    /// <param name="district">District number (e.g. "1" or "01").</param>
    /// <param name="electionYear">Election cycle year (default "2026").</param>
    [HttpGet("house")]
    public async Task<ActionResult<IEnumerable<CandidateInfo>>> GetHouseCandidates(
        [FromQuery] string state,
        [FromQuery] string district,
        [FromQuery] string electionYear = "2026")
    {
        if (string.IsNullOrWhiteSpace(state) || string.IsNullOrWhiteSpace(district))
        {
            return BadRequest("Both state and district parameters are required.");
        }

        _logger.LogInformation("Querying upcoming House candidates for {State}-{District} in {Year}", state, district, electionYear);
        var candidates = await _fecService.GetHouseCandidatesAsync(state, district, electionYear);
        return Ok(candidates);
    }

    /// <summary>
    /// Gets all declared candidates filed with the FEC for U.S. Senate in a specific state.
    /// </summary>
    /// <param name="state">Two-letter state postal abbreviation (e.g. "WI").</param>
    /// <param name="electionYear">Election cycle year (default "2026").</param>
    [HttpGet("senate")]
    public async Task<ActionResult<IEnumerable<CandidateInfo>>> GetSenateCandidates(
        [FromQuery] string state,
        [FromQuery] string electionYear = "2026")
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return BadRequest("The state parameter is required.");
        }

        _logger.LogInformation("Querying upcoming Senate candidates for {State} in {Year}", state, electionYear);
        var candidates = await _fecService.GetSenateCandidatesAsync(state, electionYear);
        return Ok(candidates);
    }

    /// <summary>
    /// Gets all declared presidential candidates filed with the FEC for an upcoming cycle.
    /// </summary>
    /// <param name="electionYear">Presidential election year (default "2028").</param>
    [HttpGet("president")]
    public async Task<ActionResult<IEnumerable<CandidateInfo>>> GetPresidentialCandidates(
        [FromQuery] string electionYear = "2028")
    {
        _logger.LogInformation("Querying upcoming Presidential candidates for {Year}", electionYear);
        var candidates = await _fecService.GetPresidentialCandidatesAsync(electionYear);
        return Ok(candidates);
    }

    /// <summary>
    /// Synchronizes declared FEC candidates into an existing ballot contest in the database. Restricted to the Reviewer role.
    /// </summary>
    [HttpPost("sync")]
    [Authorize("CandidateProfileReview")]
    public async Task<ActionResult> SyncCandidates(
        [FromQuery] int contestId,
        [FromQuery] string state,
        [FromQuery] string district = "",
        [FromQuery] string office = "H",
        [FromQuery] string electionYear = "2026")
    {
        _logger.LogInformation("Synchronizing FEC candidates into contest ID {ContestId} for {State}-{District}", contestId, state, district);
        var added = await _fecService.SyncCandidatesToContestAsync(_context, contestId, state, district, office, electionYear);
        return Ok(new { message = $"Synchronized {added} new candidates into contest {contestId}.", addedCount = added });
    }
}
