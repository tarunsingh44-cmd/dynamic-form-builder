using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Application.Security;

namespace MySetu.FormEngine.Api.Controllers;

/// <summary>
/// Generic module endpoints. There is no /api/vehicle-inspection and there never
/// will be — a module is a row reached through these same routes.
/// </summary>
[ApiController]
[Route("api/modules")]
[Produces("application/json")]
[Authorize]
public sealed class ModulesController : ControllerBase
{
    private readonly IModuleService _modules;

    public ModulesController(IModuleService modules) => _modules = modules;

    [HttpGet]
    [Authorize(Permissions.ModuleRead)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<ModuleDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(
        [FromQuery] PagedRequest request,
        [FromQuery] bool? isActive,
        CancellationToken ct)
    {
        Result<PagedResult<ModuleDto>> result = await _modules.SearchAsync(request, isActive, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Active modules and their published forms. This is what the sidebar renders,
    /// and it is the reason no module name is written in Angular source.
    /// </summary>
    [HttpGet("navigation")]
    [Authorize(Permissions.ModuleRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ModuleNavigationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Navigation(CancellationToken ct)
    {
        Result<IReadOnlyList<ModuleNavigationDto>> result = await _modules.GetNavigationAsync(ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Permissions.ModuleRead)]
    [ProducesResponseType(typeof(ApiResponse<ModuleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        Result<ModuleDto> result = await _modules.GetAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>By code, so a bookmarked module URL survives a re-import.</summary>
    [HttpGet("by-code/{code}")]
    [Authorize(Permissions.ModuleRead)]
    [ProducesResponseType(typeof(ApiResponse<ModuleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetByCode(string code, CancellationToken ct)
    {
        Result<ModuleDto> result = await _modules.GetByCodeAsync(code, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost]
    [Authorize(Permissions.ModuleWrite)]
    [ProducesResponseType(typeof(ApiResponse<ModuleDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateModuleRequest request, CancellationToken ct)
    {
        Result<ModuleDto> result = await _modules.CreateAsync(request, ct);
        return result.ToCreatedResult(HttpContext, $"/api/modules/{result.Value?.Id}");
    }

    [HttpPut("{id:guid}")]
    [Authorize(Permissions.ModuleWrite)]
    [ProducesResponseType(typeof(ApiResponse<ModuleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateModuleRequest request,
        CancellationToken ct)
    {
        Result<ModuleDto> result = await _modules.UpdateAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPatch("{id:guid}/active")]
    [Authorize(Permissions.ModuleWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive(
        Guid id,
        [FromBody] SetActiveRequest request,
        CancellationToken ct)
    {
        Result result = await _modules.SetActiveAsync(id, request.IsActive, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("reorder")]
    [Authorize(Permissions.ModuleWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reorder([FromBody] ReorderRequest request, CancellationToken ct)
    {
        Result result = await _modules.ReorderAsync(request.OrderedIds, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Permissions.ModuleWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        Result result = await _modules.DeleteAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }
}
