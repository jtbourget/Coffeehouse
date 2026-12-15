using System.Security.Claims;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Controllers
{
    /// <summary>
    /// Controller for managing the signed-in user's address. Guests' addresses stay on their device.
    /// Depends on the IAddressService interface. Never returns domain models directly.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class AddressController : ControllerBase
    {
        private readonly IAddressService _service;
        private readonly ILogger<AddressController> _logger;

        /// <summary>
        /// Initializes a new instance of the AddressController.
        /// </summary>
        /// <param name="service">The address service.</param>
        /// <param name="logger">The logger instance.</param>
        public AddressController(IAddressService service, ILogger<AddressController> logger)
        {
            _service = service;
            _logger = logger;
        }

        /// <summary>
        /// Retrieves the caller's saved address.
        /// </summary>
        /// <returns>The address DTO if found; otherwise, 404 Not Found.</returns>
        [HttpGet]
        public async Task<ActionResult<AddressResponseDto>> GetAddress()
        {
            var username = GetAuthenticatedUsername();
            if (username == null) return Unauthorized();

            _logger.LogInformation("Handling GET /api/address request for {User}.", username);
            var address = await _service.GetAddressAsync(username);

            if (address == null)
            {
                return NotFound();
            }

            return Ok(address);
        }

        /// <summary>
        /// Saves a new address or updates the existing one for the signed-in voter.
        /// </summary>
        /// <param name="request">The address request DTO to save.</param>
        /// <returns>The saved address response DTO.</returns>
        [HttpPost]
        [HttpPut]
        public async Task<ActionResult<AddressResponseDto>> SaveAddress(SaveAddressRequestDto request)
        {
            var username = GetAuthenticatedUsername();
            if (username == null) return Unauthorized();

            _logger.LogInformation("Handling {Method} /api/address request for {User}.", Request.Method, username);
            var savedAddress = await _service.SaveAddressAsync(request, username);
            return Ok(savedAddress);
        }

        private string? GetAuthenticatedUsername() =>
            User.Identity?.IsAuthenticated == true
                ? User.FindFirst(ClaimTypes.Name)?.Value
                : null;
    }
}
