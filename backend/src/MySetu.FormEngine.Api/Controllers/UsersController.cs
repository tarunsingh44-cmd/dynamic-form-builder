using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Auth;
using MySetu.FormEngine.Application.Auth.Dtos;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;

namespace MySetu.FormEngine.Api.Controllers;

[ApiController]
[Route("api/users")]
[Produces("application/json")]
[Authorize]
public sealed class UsersController : ControllerBase
{
    private readonly IUserAdminService _users;

    public UsersController(IUserAdminService users) => _users = users;

    [HttpGet]
    [Authorize(Permissions.UserRead)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<UserAdminDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromQuery] PagedRequest request, CancellationToken ct)
    {
        Result<PagedResult<UserAdminDto>> result = await _users.SearchAsync(request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost]
    [Authorize(Permissions.UserWrite)]
    [ProducesResponseType(typeof(ApiResponse<UserAdminDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        Result<UserAdminDto> result = await _users.CreateAsync(request, ct);
        return result.ToCreatedResult(HttpContext, $"/api/users/{result.Value?.Id}");
    }

    [HttpPatch("{id:guid}/active")]
    [Authorize(Permissions.UserWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive(Guid id, [FromQuery] bool isActive, CancellationToken ct)
    {
        Result result = await _users.SetActiveAsync(id, isActive, ct);
        return result.ToActionResult(HttpContext);
    }

    // Phase 9 — the Users & Roles screen. Every rule about who may change whom is
    // inside the service; the permission here is only the door.

    [HttpGet("{id:guid}")]
    [Authorize(Permissions.UserRead)]
    [ProducesResponseType(typeof(ApiResponse<UserAdminDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        Result<UserAdminDto> result = await _users.GetAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Permissions.UserWrite)]
    [ProducesResponseType(typeof(ApiResponse<UserAdminDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct)
    {
        Result<UserAdminDto> result = await _users.UpdateAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{id:guid}/reset-password")]
    [Authorize(Permissions.UserWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ResetPassword(
        Guid id,
        [FromBody] ResetPasswordRequest request,
        CancellationToken ct)
    {
        Result result = await _users.ResetPasswordAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Role names for the workflow-step editor's approver picker. Comes from the
    /// roles table — Angular never carries a hard-coded role list.
    /// </summary>
    [HttpGet("roles")]
    [Authorize(Permissions.UserRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<string>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Roles(CancellationToken ct)
    {
        Result<IReadOnlyList<string>> result = await _users.GetRoleNamesAsync(ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Phase 10 — the people a User field offers. Open to anybody who can open a form,
    /// because anybody filling one in needs the list; it returns names, not accounts.
    /// <paramref name="include"/> adds people already chosen on a record, even if they
    /// have since left, so the record still shows who was named.
    /// </summary>
    [HttpGet("lookup")]
    [Authorize(Permissions.FormRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PersonOptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> LookupPeople(
        [FromQuery] Guid? roleId,
        [FromQuery] Guid[]? include,
        CancellationToken ct)
    {
        Result<IReadOnlyList<PersonOptionDto>> result =
            await _users.LookupPeopleAsync(roleId, include ?? [], ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>Phase 10 — roles by id, for the builder's User-field settings.</summary>
    [HttpGet("lookup/roles")]
    [Authorize(Permissions.FormRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoleOptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> LookupRoles(CancellationToken ct)
    {
        Result<IReadOnlyList<RoleOptionDto>> result = await _users.LookupRolesAsync(ct);
        return result.ToActionResult(HttpContext);
    }
}
