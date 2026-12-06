using System.Security.Claims;
using Coffeehouse.Api.Authentication;
using Coffeehouse.Api.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Coffeehouse.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly DemoUserStore _userStore;
    private readonly JwtTokenService _tokenService;
    private readonly LoginRateLimiter _rateLimiter;

    public AuthController(DemoUserStore userStore, JwtTokenService tokenService, LoginRateLimiter rateLimiter)
    {
        _userStore = userStore;
        _tokenService = tokenService;
        _rateLimiter = rateLimiter;
    }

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
