namespace Coffeehouse.Api.Controllers;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Claims;
using System.Threading.Tasks;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Controller for managing candidate profiles.
/// Uses literal routes and :int route constraints on id routes.
/// Protects write operations (POST, PUT, DELETE) with the CandidateProfileWrite policy.
/// GET operations remain public (AllowAnonymous).
/// </summary>
[ApiController]
[Route("api/candidateprofiles")]
[Route("api/candidates")]
public class CandidateProfilesController : ControllerBase
{
    private static readonly HashSet<string> AllowedVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".webm", ".m4v"
    };

    private readonly ICandidateProfileService _service;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<CandidateProfilesController> _logger;

    public CandidateProfilesController(
        ICandidateProfileService service,
        IWebHostEnvironment environment,
        ILogger<CandidateProfilesController> logger)
    {
        _service = service;
        _environment = environment;
        _logger = logger;
    }

    /// <summary>
    /// Retrieves all candidate profiles, optionally filtered by district (ocdId).
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<IEnumerable<CandidateProfileResponseDto>>> GetAll([FromQuery] string? ocdId)
    {
        _logger.LogInformation("Handling GetAll candidate profiles request (ocdId: {OcdId})", ocdId);
        var (viewer, isReviewer) = GetActorInfo();
        var profiles = await _service.GetAllProfilesAsync(ocdId, viewer, isReviewer);
        return Ok(profiles);
    }

    /// <summary>
    /// Lists the verification requests waiting for review, the longest-waiting first. Restricted to Reviewer role.
    /// </summary>
    [HttpGet("pending")]
    [Authorize("CandidateProfileReview")]
    public async Task<ActionResult<IEnumerable<CandidateProfileResponseDto>>> GetPending()
    {
        _logger.LogInformation("Handling GetPending candidate profiles request.");
        return Ok(await _service.GetPendingAsync());
    }

    /// <summary>
    /// Returns the profile of a candidate on a ballot, creating it for the signed-in candidate account if there is none.
    /// </summary>
    [HttpPost("claim")]
    [Authorize("CandidateProfileWrite")]
    public async Task<ActionResult<CandidateProfileResponseDto>> Claim([FromBody] ClaimCandidateDto request)
    {
        var (actorUsername, isReviewer) = GetActorInfo();
        _logger.LogInformation("Handling Claim request for ballot candidate {CandidateId} by '{User}'", request.CandidateId, actorUsername ?? "anonymous");
        var outcome = await _service.ClaimAsync(request.CandidateId, actorUsername, isReviewer);
        return outcome.Status == ServiceOutcomeStatus.Success ? Ok(outcome.Data) : ToErrorResult(outcome);
    }

    /// <summary>
    /// Retrieves a single candidate profile by integer ID.
    /// </summary>
    [HttpGet("{id:int}")]
    [AllowAnonymous]
    public async Task<ActionResult<CandidateProfileResponseDto>> GetById(int id)
    {
        _logger.LogInformation("Handling GetById candidate profile request for ID {Id}", id);
        var (viewer, isReviewer) = GetActorInfo();
        var profile = await _service.GetProfileAsync(id, viewer, isReviewer);
        if (profile == null)
        {
            return NotFound(new ProblemDetails
            {
                Title = "Candidate Profile Not Found",
                Detail = $"Candidate profile with ID {id} was not found.",
                Status = StatusCodes.Status404NotFound
            });
        }

        return Ok(profile);
    }

    /// <summary>
    /// Creates a new candidate profile. Protected by CandidateProfileWrite policy.
    /// </summary>
    [HttpPost]
    [Authorize("CandidateProfileWrite")]
    public async Task<ActionResult<CandidateProfileResponseDto>> Create([FromBody] SaveCandidateProfileRequestDto request)
    {
        var (actorUsername, _) = GetActorInfo();
        _logger.LogInformation("Handling Create candidate profile request for '{Name}' by '{User}'", request.Name, actorUsername ?? "anonymous");
        var outcome = await _service.CreateProfileAsync(request, actorUsername);

        switch (outcome.Status)
        {
            case ServiceOutcomeStatus.Success:
                _logger.LogInformation("Created candidate profile with ID {Id} for '{Name}'.", outcome.Data!.Id, outcome.Data.Name);
                return CreatedAtAction(nameof(GetById), new { id = outcome.Data!.Id }, outcome.Data);
            default:
                return ToErrorResult(outcome);
        }
    }

    /// <summary>
    /// Updates an existing candidate profile by integer ID. Restricted to the verified owner (or Reviewer).
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize("CandidateProfileWrite")]
    public async Task<IActionResult> Update(int id, [FromBody] SaveCandidateProfileRequestDto request)
    {
        var (actorUsername, isReviewer) = GetActorInfo();
        _logger.LogInformation("Handling Update candidate profile request for ID {Id} by '{User}'", id, actorUsername ?? "anonymous");
        var outcome = await _service.UpdateProfileAsync(id, request, actorUsername, isReviewer);

        if (outcome.Status == ServiceOutcomeStatus.Success)
        {
            _logger.LogInformation("Updated candidate profile with ID {Id}.", id);
            return NoContent();
        }

        return ToErrorResult(outcome);
    }

    /// <summary>
    /// Candidate profile deletion is disabled for all users.
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize("CandidateProfileWrite")]
    public async Task<IActionResult> Delete(int id)
    {
        var (actorUsername, isReviewer) = GetActorInfo();
        _logger.LogInformation("Handling Delete candidate profile request for ID {Id} by '{User}'", id, actorUsername ?? "anonymous");
        var outcome = await _service.DeleteProfileAsync(id, actorUsername, isReviewer);

        if (outcome.Status == ServiceOutcomeStatus.Success)
        {
            _logger.LogInformation("Deleted candidate profile with ID {Id}.", id);
            return NoContent();
        }

        return ToErrorResult(outcome);
    }

    /// <summary>
    /// Submits verification credentials for a candidate profile.
    /// </summary>
    [HttpPost("{id:int}/verification-request")]
    [Authorize("CandidateProfileWrite")]
    public async Task<ActionResult<CandidateProfileResponseDto>> RequestVerification(int id, [FromBody] RequestVerificationDto request)
    {
        var (actorUsername, isReviewer) = GetActorInfo();
        _logger.LogInformation("Handling RequestVerification for candidate profile ID {Id} by '{User}'", id, actorUsername ?? "anonymous");
        var outcome = await _service.RequestVerificationAsync(id, request, actorUsername, isReviewer);
        return outcome.Status == ServiceOutcomeStatus.Success
            ? Ok(outcome.Data)
            : ToErrorResult(outcome);
    }

    /// <summary>
    /// Approves or rejects a pending verification request. Restricted to Reviewer role.
    /// </summary>
    [HttpPost("{id:int}/verify")]
    [Authorize("CandidateProfileReview")]
    public async Task<ActionResult<CandidateProfileResponseDto>> ReviewVerification(int id, [FromBody] ReviewVerificationDto request)
    {
        var reviewer = User.FindFirst(ClaimTypes.Name)?.Value ?? "reviewer";
        _logger.LogInformation("Handling ReviewVerification for candidate profile ID {Id} by {Reviewer} (Approve: {Approve})",
            id, reviewer, request.Approve);
        var outcome = await _service.ReviewVerificationAsync(id, request, reviewer);
        return outcome.Status == ServiceOutcomeStatus.Success
            ? Ok(outcome.Data)
            : ToErrorResult(outcome);
    }

    /// <summary>
    /// Adds a video by URL to a verified candidate profile. Protected by CandidateProfileWrite policy.
    /// </summary>
    [HttpPost("{id:int}/videos")]
    [Authorize("CandidateProfileWrite")]
    public async Task<ActionResult<VideoResponseDto>> AddVideo(int id, [FromBody] SaveVideoRequestDto request)
    {
        var (actorUsername, isReviewer) = GetActorInfo();
        _logger.LogInformation("Handling AddVideo request for candidate profile ID {Id}", id);
        var outcome = await _service.AddVideoAsync(id, request, actorUsername, isReviewer);

        if (outcome.Status == ServiceOutcomeStatus.Success)
        {
            _logger.LogInformation("Added video to candidate profile ID {Id}.", id);
            return Ok(outcome.Data);
        }

        return ToErrorResult(outcome);
    }

    /// <summary>
    /// Uploads a recorded or selected video file to a verified candidate profile and hosts it statically.
    /// </summary>
    [HttpPost("{id:int}/videos/upload")]
    [Authorize("CandidateProfileWrite")]
    [RequestSizeLimit(100_000_000)]
    public async Task<ActionResult<VideoResponseDto>> UploadVideo(int id, [FromForm] string title, IFormFile? file)
    {
        var (actorUsername, isReviewer) = GetActorInfo();
        _logger.LogInformation("Handling UploadVideo request for candidate profile ID {Id}", id);

        var profile = await _service.GetProfileAsync(id, actorUsername, isReviewer);
        if (profile == null)
        {
            return NotFound(new ProblemDetails
            {
                Title = "Candidate Profile Not Found",
                Detail = $"Candidate profile with ID {id} was not found.",
                Status = StatusCodes.Status404NotFound
            });
        }

        if (!profile.IsVerified)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Title = "Verification Required",
                Detail = "Only verified candidates can upload videos. Complete verification first.",
                Status = StatusCodes.Status403Forbidden
            });
        }

        // The owner's name is only returned to the owner, so anyone else gets null here.
        if (!isReviewer && (string.IsNullOrWhiteSpace(actorUsername) ||
            !string.Equals(profile.OwnerUsername, actorUsername.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Title = "Verification Required",
                Detail = "You can only upload videos to the candidate profile you have verified as.",
                Status = StatusCodes.Status403Forbidden
            });
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Validation Error",
                Detail = "Video title is required.",
                Status = StatusCodes.Status400BadRequest
            });
        }

        if (file == null || file.Length == 0)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Validation Error",
                Detail = "A non-empty video file is required.",
                Status = StatusCodes.Status400BadRequest
            });
        }

        var extension = Path.GetExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(extension) || !AllowedVideoExtensions.Contains(extension))
        {
            extension = ".mp4";
        }

        var webRoot = _environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
        var videosDir = Path.Combine(webRoot, "videos");
        Directory.CreateDirectory(videosDir);

        var fileName = $"{id}_{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var filePath = Path.Combine(videosDir, fileName);

        await using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        var outcome = await _service.AddVideoAsync(id, new SaveVideoRequestDto
        {
            Title = title.Trim(),
            VideoUrl = $"/videos/{fileName}"
        }, actorUsername, isReviewer);

        if (outcome.Status == ServiceOutcomeStatus.Success)
        {
            _logger.LogInformation("Uploaded video '{FileName}' for candidate profile ID {Id}.", fileName, id);
            return Ok(outcome.Data);
        }

        return ToErrorResult(outcome);
    }

    private (string? Username, bool IsReviewer) GetActorInfo()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return (null, false);
        }

        var username = User.FindFirst(ClaimTypes.Name)?.Value;
        var role = User.FindFirst(ClaimTypes.Role)?.Value;
        return (username, string.Equals(role, "Reviewer", StringComparison.OrdinalIgnoreCase));
    }

    private ActionResult ToErrorResult<T>(ServiceOutcome<T> outcome)
    {
        return outcome.Status switch
        {
            ServiceOutcomeStatus.NotFound => NotFound(new ProblemDetails
            {
                Title = "Candidate Profile Not Found",
                Detail = outcome.ErrorMessage,
                Status = StatusCodes.Status404NotFound
            }),
            ServiceOutcomeStatus.Duplicate => Conflict(new ProblemDetails
            {
                Title = "Duplicate Candidate Profile",
                Detail = outcome.ErrorMessage,
                Status = StatusCodes.Status409Conflict
            }),
            ServiceOutcomeStatus.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Title = "Verification Required",
                Detail = outcome.ErrorMessage,
                Status = StatusCodes.Status403Forbidden
            }),
            _ => BadRequest(new ProblemDetails
            {
                Title = "Validation Error",
                Detail = outcome.ErrorMessage,
                Status = StatusCodes.Status400BadRequest
            })
        };
    }
}
