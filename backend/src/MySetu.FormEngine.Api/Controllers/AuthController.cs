using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Auth;
using MySetu.FormEngine.Application.Auth.Dtos;
using MySetu.FormEngine.Application.Common;

namespace MySetu.FormEngine.Api.Controllers;

/// <summary>
/// Thin by design: every action validates the model (done by [ApiController]),
/// calls the service, and converts the Result. No business logic here.
/// </summary>
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController : ControllerBase
{
    private readonly IAuthService _auth;

    public AuthController(IAuthService auth) => _auth = auth;

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<AuthTokensDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        Result<AuthTokensDto> result = await _auth.LoginAsync(request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<AuthTokensDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest request, CancellationToken ct)
    {
        Result<AuthTokensDto> result = await _auth.RefreshAsync(request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Logout([FromBody] RefreshRequest request, CancellationToken ct)
    {
        Result result = await _auth.LogoutAsync(request.RefreshToken, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// The client calls this on boot to learn its roles and permissions. The values
    /// drive UI only; the server re-checks them on every subsequent request.
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<CurrentUserDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        Result<CurrentUserDto> result = await _auth.GetCurrentUserAsync(ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        CancellationToken ct)
    {
        Result result = await _auth.ChangePasswordAsync(request, ct);
        return result.ToActionResult(HttpContext);
    }
}
