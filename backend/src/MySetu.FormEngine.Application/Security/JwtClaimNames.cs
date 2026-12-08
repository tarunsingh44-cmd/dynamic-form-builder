namespace MySetu.FormEngine.Application.Security;

/// <summary>
/// The exact claim types this engine issues and validates.
///
/// Short JWT names are used deliberately, and the token handler's inbound and
/// outbound claim-type maps are both bypassed. The trap otherwise: writing a token
/// with <c>ClaimTypes.Role</c> silently emits <c>"role"</c> (the handler's outbound
/// map rewrites the long WS-* URIs), so a validator configured with
/// <c>RoleClaimType = ClaimTypes.Role</c> finds no roles and every role check fails
/// quietly. Issuing and validating the same short names removes the mapping from
/// the picture entirely.
///
/// <see cref="Permissions.ClaimType"/> must stay equal to <see cref="Permission"/>;
/// the smoke checks assert it.
/// </summary>
public static class JwtClaimNames
{
    public const string Subject = "sub";
    public const string TokenId = "jti";
    public const string Name = "name";
    public const string Email = "email";
    public const string Role = "role";
    public const string Permission = "perm";
    public const string FullName = "full_name";
}
