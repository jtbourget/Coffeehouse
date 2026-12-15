using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Controllers
{
    /// <summary>
    /// Controller for managing the signed-in user's favorite candidates.
    /// Depends on the IFavoritesService interface. Never returns domain models directly.
    /// </summary>
    [ApiController]
    public class FavoritesController : ControllerBase
    {
        private readonly IFavoritesService _service;
        private readonly ILogger<FavoritesController> _logger;

        /// <summary>
        /// Initializes a new instance of the FavoritesController.
        /// </summary>
        /// <param name="service">The favorites service.</param>
        /// <param name="logger">The logger instance.</param>
        public FavoritesController(IFavoritesService service, ILogger<FavoritesController> logger)
        {
            _service = service;
            _logger = logger;
        }

        /// <summary>
        /// Retrieves the caller's favorites for a specific election.
        /// Anonymous callers receive an empty list so the ballot can still be browsed as a guest.
        /// </summary>
        /// <param name="electionId">The election ID.</param>
        /// <returns>A list of favorite candidates.</returns>
        [HttpGet("api/elections/{electionId}/favorites")]
        [AllowAnonymous]
        public async Task<ActionResult<IEnumerable<FavoriteCandidateResponseDto>>> GetFavoritesForElection(int electionId)
        {
            _logger.LogInformation("Handling GET /api/elections/{ElectionId}/favorites request.", electionId);
            var username = GetAuthenticatedUsername();
            if (username == null) return Ok(Array.Empty<FavoriteCandidateResponseDto>());

            var favorites = await _service.GetFavoritesForElectionAsync(electionId, username);
            return Ok(favorites);
        }

        /// <summary>
        /// Sets or replaces a favorite candidate for a contest.
        /// </summary>
        /// <param name="contestId">The contest ID.</param>
        /// <param name="candidateId">The candidate ID.</param>
        /// <returns>No content on success; 404 if the candidate is not running in the contest.</returns>
        [HttpPut("api/favorites/{contestId}/{candidateId}")]
        [Authorize]
        public async Task<IActionResult> SetFavorite(int contestId, int candidateId)
        {
            _logger.LogInformation("Handling PUT /api/favorites/{ContestId}/{CandidateId} request.", contestId, candidateId);
            var username = GetAuthenticatedUsername();
            if (username == null) return Unauthorized();

            return await _service.SetFavoriteAsync(contestId, candidateId, username) ? NoContent() : NotFound();
        }

        /// <summary>
        /// Removes a favorite candidate for a contest.
        /// </summary>
        /// <param name="contestId">The contest ID.</param>
        /// <returns>No content on success.</returns>
        [HttpDelete("api/favorites/{contestId}")]
        [Authorize]
        public async Task<IActionResult> RemoveFavorite(int contestId)
        {
            _logger.LogInformation("Handling DELETE /api/favorites/{ContestId} request.", contestId);
            var username = GetAuthenticatedUsername();
            if (username == null) return Unauthorized();

            await _service.RemoveFavoriteAsync(contestId, username);
            return NoContent();
        }

        private string? GetAuthenticatedUsername() =>
            User.Identity?.IsAuthenticated == true
                ? User.FindFirst(ClaimTypes.Name)?.Value
                : null;
    }
}
