using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using Coffeehouse.Api.Authentication;
using Coffeehouse.Api.Configuration;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace Coffeehouse.Api.Tests.Unit;

public class JwtTokenServiceAndRateLimiterTests
{
    [Fact]
    public void GenerateToken_EmbedsUsernameAndRoleClaims()
    {
        var options = Options.Create(new AuthenticationOptions
        {
            Enabled = true,
            Issuer = "CoffeehouseTestIssuer",
            Audience = "CoffeehouseTestAudience",
            SigningKey = "ThisIsATestSigningKeyThatIsLongEnoughForHmacSha256!",
            AccessTokenMinutes = 30
        });

        var service = new JwtTokenService(options);
        var user = new DemoUser
        {
            Id = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            Username = "instructor",
            PasswordHash = "hash",
            Role = "Reviewer"
        };

        var result = service.GenerateToken(user);
        Assert.False(string.IsNullOrWhiteSpace(result.Token));
        Assert.Equal(1800, result.ExpiresInSeconds);
        Assert.Equal("Reviewer", result.Role);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(result.Token);
        Assert.Equal("CoffeehouseTestIssuer", jwt.Issuer);
        Assert.Contains(jwt.Claims, c => c.Type == ClaimTypes.Name && c.Value == "instructor");
        Assert.Contains(jwt.Claims, c => c.Type == ClaimTypes.Role && c.Value == "Reviewer");
    }

    [Fact]
    public void LoginRateLimiter_BlocksAfterMaxAttempts()
    {
        var limiter = new LoginRateLimiter(new RateLimitOptions
        {
            MaxAttempts = 3,
            Window = TimeSpan.FromMinutes(1)
        });

        var features = new FeatureCollection();
        features.Set<IHttpConnectionFeature>(new HttpConnectionFeature
        {
            RemoteIpAddress = IPAddress.Loopback
        });

        Assert.True(limiter.IsAllowed(features));
        Assert.True(limiter.IsAllowed(features));
        Assert.True(limiter.IsAllowed(features));
        Assert.False(limiter.IsAllowed(features));
    }
}
