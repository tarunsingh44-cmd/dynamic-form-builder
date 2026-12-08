namespace MySetu.FormEngine.Infrastructure.Identity;

/// <summary>
/// Server-side refresh token. Access tokens stay short-lived (minutes) and are not
/// revocable; revocation happens here, so a disabled user loses access on their next
/// refresh rather than whenever their JWT happens to expire.
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    /// <summary>Opaque random value. Only its hash would be needed for extra hardening.</summary>
    public string Token { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }

    /// <summary>Set when this token was rotated, pointing at its replacement.</summary>
    public string? ReplacedByToken { get; set; }

    public string? CreatedByIp { get; set; }

    public bool IsExpired(DateTimeOffset nowUtc) => nowUtc >= ExpiresAtUtc;
    public bool IsActive(DateTimeOffset nowUtc) => RevokedAtUtc is null && !IsExpired(nowUtc);

    public ApplicationUser? User { get; set; }
}
