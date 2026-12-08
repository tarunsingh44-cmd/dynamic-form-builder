using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Auth;
using MySetu.FormEngine.Application.Auth.Dtos;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;

namespace MySetu.FormEngine.Api.Controllers;

/// <summary>
/// Phase 9 — roles and what each may do.
///
/// Thin, like every controller here. The rules that make this safe to hand over —
/// Administrator is locked, nobody grants what they do not hold, a role in use
/// cannot be deleted — live in the service, where they cannot be skipped by calling
/// a different endpoint.
/// </summary>
[ApiController]
[Route("api/roles")]
[Produces("application/json")]
[Authorize]
public sealed class RolesController : ControllerBase
{
    private readonly IRoleAdminService _roles;

    public RolesController(IRoleAdminService roles) => _roles = roles;

    [HttpGet]
    [Authorize(Permissions.UserRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoleDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        Result<IReadOnlyList<RoleDto>> result = await _roles.ListAsync(ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>Every permission the engine knows, with a label and a sentence each.</summary>
    [HttpGet("permissions")]
    [Authorize(Permissions.UserRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PermissionDto>>), StatusCodes.Status200OK)]
    public IActionResult PermissionCatalog()
    {
        Result<IReadOnlyList<PermissionDto>> result = _roles.GetPermissionCatalog();
        return result.ToActionResult(HttpContext);
    }

    [HttpPost]
    [Authorize(Permissions.UserWrite)]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] SaveRoleRequest request, CancellationToken ct)
    {
        Result<RoleDto> result = await _roles.CreateAsync(request, ct);
        return result.ToCreatedResult(HttpContext, $"/api/roles/{result.Value?.Id}");
    }

    [HttpPut("{id:guid}")]
    [Authorize(Permissions.UserWrite)]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveRoleRequest request, CancellationToken ct)
    {
        Result<RoleDto> result = await _roles.UpdateAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Permissions.UserWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        Result result = await _roles.DeleteAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }
}
