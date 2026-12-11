using System.ComponentModel.DataAnnotations;

namespace Coffeehouse.Api.Configuration;

/// <summary>
/// Configuration options bound from the <c>Authentication</c> configuration section.
/// </summary>
public class AuthenticationOptions
{
    /// <summary>
    /// Configuration section key.
    /// </summary>
    public const string SectionName = "Authentication";

    /// <summary>
    /// Gets or sets whether JWT bearer authentication is enforced.
    /// </summary>
    [Required]
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the expected JWT issuer (<c>iss</c> claim).
    /// </summary>
    [Required]
    public string Issuer { get; set; } = "CoffeehouseTeachingApi";

    /// <summary>
    /// Gets or sets the expected JWT audience (<c>aud</c> claim).
    /// </summary>
    [Required]
    public string Audience { get; set; } = "CoffeehouseStudents";

    /// <summary>
    /// Gets or sets access token lifetime in minutes.
    /// </summary>
    [Range(1, 1440)]
    public int AccessTokenMinutes { get; set; } = 60;

    /// <summary>
    /// Gets or sets the symmetric HMAC-SHA256 signing key.
    /// </summary>
    [Required]
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether development startup automatically generates a signing key into user secrets when absent.
    /// </summary>
    public bool AutoGenerateSigningKey { get; set; } = true;
}
