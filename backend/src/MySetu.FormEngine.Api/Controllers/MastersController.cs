using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Application.Security;

namespace MySetu.FormEngine.Api.Controllers;

[ApiController]
[Route("api/masters")]
[Produces("application/json")]
[Authorize]
public sealed class MastersController : ControllerBase
{
    private readonly IMasterDataService _masters;

    public MastersController(IMasterDataService masters) => _masters = masters;

    // ---------------------------------------------------------------- masters

    [HttpGet]
    [Authorize(Permissions.MasterRead)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<MasterDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(
        [FromQuery] PagedRequest request,
        [FromQuery] bool? isActive,
        CancellationToken ct)
    {
        Result<PagedResult<MasterDto>> result = await _masters.SearchAsync(request, isActive, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Permissions.MasterRead)]
    [ProducesResponseType(typeof(ApiResponse<MasterDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        Result<MasterDto> result = await _masters.GetAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost]
    [Authorize(Permissions.MasterWrite)]
    [ProducesResponseType(typeof(ApiResponse<MasterDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateMasterRequest request, CancellationToken ct)
    {
        Result<MasterDto> result = await _masters.CreateAsync(request, ct);
        return result.ToCreatedResult(HttpContext, $"/api/masters/{result.Value?.Id}");
    }

    [HttpPut("{id:guid}")]
    [Authorize(Permissions.MasterWrite)]
    [ProducesResponseType(typeof(ApiResponse<MasterDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateMasterRequest request,
        CancellationToken ct)
    {
        Result<MasterDto> result = await _masters.UpdateAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPatch("{id:guid}/active")]
    [Authorize(Permissions.MasterWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive(
        Guid id,
        [FromBody] SetActiveRequest request,
        CancellationToken ct)
    {
        Result result = await _masters.SetActiveAsync(id, request.IsActive, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Permissions.MasterWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        Result result = await _masters.DeleteAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    // ------------------------------------------------------------------ items

    [HttpGet("{masterId:guid}/items")]
    [Authorize(Permissions.MasterRead)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<MasterItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchItems(
        Guid masterId,
        [FromQuery] PagedRequest request,
        CancellationToken ct)
    {
        Result<PagedResult<MasterItemDto>> result = await _masters.SearchItemsAsync(masterId, request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{masterId:guid}/items")]
    [Authorize(Permissions.MasterWrite)]
    [ProducesResponseType(typeof(ApiResponse<MasterItemDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateItem(
        Guid masterId,
        [FromBody] CreateMasterItemRequest request,
        CancellationToken ct)
    {
        Result<MasterItemDto> result = await _masters.CreateItemAsync(masterId, request, ct);
        return result.ToCreatedResult(HttpContext, $"/api/masters/{masterId}/items/{result.Value?.Id}");
    }

    [HttpPut("{masterId:guid}/items/{itemId:guid}")]
    [Authorize(Permissions.MasterWrite)]
    [ProducesResponseType(typeof(ApiResponse<MasterItemDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateItem(
        Guid masterId,
        Guid itemId,
        [FromBody] UpdateMasterItemRequest request,
        CancellationToken ct)
    {
        Result<MasterItemDto> result = await _masters.UpdateItemAsync(masterId, itemId, request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPatch("{masterId:guid}/items/{itemId:guid}/active")]
    [Authorize(Permissions.MasterWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetItemActive(
        Guid masterId,
        Guid itemId,
        [FromBody] SetActiveRequest request,
        CancellationToken ct)
    {
        Result result = await _masters.SetItemActiveAsync(masterId, itemId, request.IsActive, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpDelete("{masterId:guid}/items/{itemId:guid}")]
    [Authorize(Permissions.MasterWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteItem(Guid masterId, Guid itemId, CancellationToken ct)
    {
        Result result = await _masters.DeleteItemAsync(masterId, itemId, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Options for a dropdown, addressed by master code. This is the endpoint the
    /// Phase 3 renderer calls — which is why dropdown values are never compiled into
    /// Angular.
    /// </summary>
    [HttpGet("lookup/{masterCode}")]
    [Authorize(Permissions.MasterRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<LookupOptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Lookup(string masterCode, CancellationToken ct)
    {
        Result<IReadOnlyList<LookupOptionDto>> result = await _masters.GetLookupAsync(masterCode, ct);
        return result.ToActionResult(HttpContext);
    }
}
