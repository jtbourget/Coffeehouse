using System.Security.Claims;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Controllers;

/// <summary>
/// Controller for managing an authenticated voter's profile and saved registered address.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class VoterProfileController : ControllerBase
{
    private readonly IAddressService _addressService;
    private readonly ILogger<VoterProfileController> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="VoterProfileController"/>.
    /// </summary>
    /// <param name="addressService">Service for persisting per-user voter addresses.</param>
    /// <param name="logger">Logger instance.</param>
    public VoterProfileController(IAddressService addressService, ILogger<VoterProfileController> logger)
    {
        _addressService = addressService;
        _logger = logger;
    }

    /// <summary>
    /// Returns the authenticated user's username, role, and saved voter address.
    /// </summary>
    /// <returns>The voter profile payload for the caller.</returns>
    [HttpGet]
    public async Task<ActionResult<VoterProfileDto>> GetProfile()
    {
        var username = User.FindFirst(ClaimTypes.Name)?.Value;
        if (string.IsNullOrWhiteSpace(username))
        {
            return Unauthorized();
        }

        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? "Voter";
        var address = await _addressService.GetAddressAsync(username);
        return Ok(new VoterProfileDto
        {
            Username = username,
            Role = role,
            Address = address
        });
    }

    /// <summary>
    /// Saves or updates the registered voting address belonging to the authenticated caller.
    /// </summary>
    /// <param name="request">Address fields to associate with the caller's username.</param>
    /// <returns>The saved address response DTO.</returns>
    [HttpPut("address")]
    public async Task<ActionResult<AddressResponseDto>> UpdateAddress([FromBody] SaveAddressRequestDto request)
    {
        var username = User.FindFirst(ClaimTypes.Name)?.Value;
        if (string.IsNullOrWhiteSpace(username))
        {
            return Unauthorized();
        }

        _logger.LogInformation("Updating voter profile address for '{Username}'.", username);
        var saved = await _addressService.SaveAddressAsync(request, username);
        return Ok(saved);
    }
}

/// <summary>
/// Response payload representing an authenticated voter's identity and saved address.
/// </summary>
public class VoterProfileDto
{
    /// <summary>
    /// Authenticated caller username.
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Caller authorization role (<c>Voter</c>, <c>Candidate</c>, or <c>Reviewer</c>).
    /// </summary>
    public string Role { get; set; } = "Voter";

    /// <summary>
    /// The caller's saved address, or <c>null</c> if none has been saved yet.
    /// </summary>
    public AddressResponseDto? Address { get; set; }
}
