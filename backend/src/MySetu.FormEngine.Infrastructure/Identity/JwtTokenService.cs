using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Auth;
using MySetu.FormEngine.Application.Security;

namespace MySetu.FormEngine.Infrastructure.Identity;

/// <summary>
/// Issues signed access tokens carrying the caller's roles and permissions.
/// Permissions travel as claims so authorization is a local check per request with
/// no database round-trip, while revocation still works through refresh rotation.
/// </summary>
public sealed class JwtTokenService : ITokenService
{
    private readonly JwtOptions _options;
    private readonly IDateTimeProvider _clock;

    public JwtTokenService(IOptions<JwtOptions> options, IDateTimeProvider clock)
    {
        _options = options.Value;
        _clock = clock;
    }

    public (string token, DateTimeOffset expiresAtUtc) CreateAccessToken(
        Guid userId,
        string userName,
        string email,
        IEnumerable<string> roles,
        IEnumerable<string> permissions)
    {
        DateTimeOffset now = _clock.UtcNow;
        DateTimeOffset expiresAt = now.AddMinutes(_options.AccessTokenMinutes);

        List<Claim> claims =
        [
            new(JwtClaimNames.Subject, userId.ToString()),
            new(JwtClaimNames.TokenId, Guid.NewGuid().ToString()),
            new(JwtClaimNames.Name, userName)
        ];

        if (!string.IsNullOrWhiteSpace(email))
        {
            claims.Add(new Claim(JwtClaimNames.Email, email));
        }

        foreach (string role in roles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            claims.Add(new Claim(JwtClaimNames.Role, role));
        }

        foreach (string permission in permissions.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            claims.Add(new Claim(Permissions.ClaimType, permission));
        }

        SymmetricSecurityKey key = new(Encoding.UTF8.GetBytes(_options.SigningKey));
        SigningCredentials credentials = new(key, SecurityAlgorithms.HmacSha256);

        JwtSecurityToken token = new(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        // A handler instance with an empty outbound map: claim types are written
        // exactly as constructed above, with no WS-* rewriting.
        JwtSecurityTokenHandler handler = new() { OutboundClaimTypeMap = new Dictionary<string, string>() };

        return (handler.WriteToken(token), expiresAt);
    }

    /// <summary>Opaque, cryptographically random, never derived from user data.</summary>
    public string CreateRefreshToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
}
