using System.Security.Claims;
using Coffeehouse.Api.Authentication;
using Coffeehouse.Api.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Coffeehouse.Api.Controllers;

/// <summary>
/// Handles JWT authentication, self-service account registration, and caller identity inspection.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly DemoUserStore _userStore;
    private readonly JwtTokenService _tokenService;
    private readonly LoginRateLimiter _rateLimiter;

    /// <summary>
    /// Initializes a new instance of <see cref="AuthController"/>.
    /// </summary>
    /// <param name="userStore">The user store containing seeded and registered accounts.</param>
    /// <param name="tokenService">JWT generator for issuing signed bearer tokens.</param>
    /// <param name="rateLimiter">Per-IP rate limiter for authentication attempts.</param>
    public AuthController(DemoUserStore userStore, JwtTokenService tokenService, LoginRateLimiter rateLimiter)
    {
        _userStore = userStore;
        _tokenService = tokenService;
        _rateLimiter = rateLimiter;
    }

    /// <summary>
    /// Authenticates an existing Voter, Candidate, or Reviewer and returns a signed JWT.
    /// </summary>
    /// <param name="request">Username and plaintext password credentials.</param>
    /// <returns>200 OK with <see cref="LoginResponse"/>, 401 Unauthorized, or 429 Too Many Requests.</returns>
    [HttpPost("login")]
    [AllowAnonymous]
    public IActionResult Login([FromBody] LoginRequest request)
    {
        if (!_rateLimiter.IsAllowed(HttpContext.Features))
        {
            Response.Headers.Append("Retry-After", "60");
            return StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (!_userStore.TryGetUser(request.Username, out var user) ||
            _userStore.VerifyPassword(user, request.Password) == PasswordVerificationResult.Failed)
        {
            return Unauthorized();
        }

        var result = _tokenService.GenerateToken(user);
        Response.Headers.CacheControl = "no-store";
        return Ok(new LoginResponse
        {
            AccessToken = result.Token,
            TokenType = "Bearer",
            ExpiresIn = result.ExpiresInSeconds,
            Username = user.Username,
            Role = result.Role,
        });
    }

    /// <summary>
    /// Self-registers a new <c>Voter</c> or <c>Candidate</c> account and immediately returns a signed JWT.
    /// </summary>
    /// <param name="request">Registration payload specifying username, password, and role.</param>
    /// <returns>200 OK with <see cref="LoginResponse"/>, 400 Bad Request, or 429 Too Many Requests.</returns>
    [HttpPost("register")]
    [AllowAnonymous]
    public IActionResult Register([FromBody] RegisterRequest request)
    {
        if (!_rateLimiter.IsAllowed(HttpContext.Features))
        {
            Response.Headers.Append("Retry-After", "60");
            return StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (!_userStore.TryRegisterUser(request.Username, request.Password, request.Role, out var user, out var error) || user == null)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Registration Failed",
                Detail = error ?? "Could not register account.",
                Status = StatusCodes.Status400BadRequest
            });
        }

        var result = _tokenService.GenerateToken(user);
        Response.Headers.CacheControl = "no-store";
        return Ok(new LoginResponse
        {
            AccessToken = result.Token,
            TokenType = "Bearer",
            ExpiresIn = result.ExpiresInSeconds,
            Username = user.Username,
            Role = result.Role,
        });
    }

    /// <summary>
    /// Returns the authenticated caller's username and role extracted from the JWT claims.
    /// </summary>
    /// <returns>200 OK with username and role metadata, or 401 Unauthorized.</returns>
    [HttpGet("me")]
    [Authorize]
    public IActionResult Me()
    {
        var username = User.FindFirst(ClaimTypes.Name)?.Value;
        if (string.IsNullOrWhiteSpace(username))
        {
            return Unauthorized();
        }

        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? "Candidate";
        return Ok(new { username, role });
    }
}
