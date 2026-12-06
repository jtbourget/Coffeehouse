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

    public VoterProfileController(IAddressService addressService, ILogger<VoterProfileController> logger)
    {
        _addressService = addressService;
        _logger = logger;
    }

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

public class VoterProfileDto
{
    public string Username { get; set; } = string.Empty;
    public string Role { get; set; } = "Voter";
    public AddressResponseDto? Address { get; set; }
}
