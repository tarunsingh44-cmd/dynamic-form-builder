using System.ComponentModel.DataAnnotations;

namespace MySetu.FormEngine.Infrastructure.Identity;

/// <summary>
/// Bound from configuration section "Jwt" and validated at startup, so a missing or
/// weak signing key fails the app on boot rather than at first login.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = string.Empty;

    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>
    /// HMAC signing key. Must be at least 32 bytes for HS256. Keep it in user secrets
    /// or an environment variable in every real environment — never in appsettings.
    /// </summary>
    [Required, MinLength(32)]
    public string SigningKey { get; set; } = string.Empty;

    [Range(1, 1440)]
    public int AccessTokenMinutes { get; set; } = 60;

    [Range(1, 90)]
    public int RefreshTokenDays { get; set; } = 7;

    /// <summary>Allowed clock drift between the API server and the token issuer.</summary>
    [Range(0, 300)]
    public int ClockSkewSeconds { get; set; } = 30;
}
