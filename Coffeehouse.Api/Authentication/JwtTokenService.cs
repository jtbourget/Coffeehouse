using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Coffeehouse.Api.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Coffeehouse.Api.Authentication;

/// <summary>
/// Generates signed HMAC-SHA256 JSON Web Tokens for authenticated users.
/// </summary>
public class JwtTokenService
{
    private readonly AuthenticationOptions _options;

    /// <summary>
    /// Initializes a new instance of <see cref="JwtTokenService"/>.
    /// </summary>
    /// <param name="options">JWT configuration options.</param>
    public JwtTokenService(IOptions<AuthenticationOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>
    /// Mints a signed JWT containing subject, username, and role claims for the specified user.
    /// </summary>
    /// <param name="user">The authenticated user record.</param>
    /// <returns>The encoded token string, lifetime in seconds, and resolved role.</returns>
    public LoginResult GenerateToken(DemoUser user)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var issuedAt = DateTime.UtcNow;
        var expiresAt = issuedAt.AddMinutes(_options.AccessTokenMinutes);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString("D")),
            new Claim(JwtRegisteredClaimNames.Name, user.Username),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("D")),
            new Claim(JwtRegisteredClaimNames.Iat, EpochSeconds(issuedAt).ToString(), ClaimValueTypes.Integer64),
        };

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: issuedAt,
            expires: expiresAt,
            signingCredentials: credentials);

        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);
        return new LoginResult(tokenString, _options.AccessTokenMinutes * 60, user.Role);
    }

    /// <summary>
    /// Generates a cryptographically random 256-bit Base64 signing key.
    /// </summary>
    /// <returns>A Base64-encoded random key string.</returns>
    public static string GenerateRandomSigningKey()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes);
    }

    private static long EpochSeconds(DateTime time) => new DateTimeOffset(time).ToUnixTimeSeconds();

    /// <summary>
    /// Represents a newly issued JWT and its expiration metadata.
    /// </summary>
    /// <param name="Token">The serialized JWT bearer token.</param>
    /// <param name="ExpiresInSeconds">Lifetime of the token in seconds.</param>
    /// <param name="Role">The role claim embedded in the token.</param>
    public record LoginResult(string Token, int ExpiresInSeconds, string Role);
}
