using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Application.Security;

namespace MySetu.FormEngine.Api.Controllers;

[ApiController]
[Route("api/forms")]
[Produces("application/json")]
[Authorize]
public sealed class FormsController : ControllerBase
{
    private readonly IFormDefinitionService _forms;
    private readonly IFormStructureService _structure;

    public FormsController(IFormDefinitionService forms, IFormStructureService structure)
    {
        _forms = forms;
        _structure = structure;
    }

    [HttpGet]
    [Authorize(Permissions.FormRead)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<FormDefinitionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(
        [FromQuery] PagedRequest request,
        [FromQuery] FormQuery query,
        CancellationToken ct)
    {
        Result<PagedResult<FormDefinitionDto>> result = await _forms.SearchAsync(request, query, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Permissions.FormRead)]
    [ProducesResponseType(typeof(ApiResponse<FormDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        Result<FormDefinitionDto> result = await _forms.GetAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost]
    [Authorize(Permissions.FormWrite)]
    [ProducesResponseType(typeof(ApiResponse<FormDefinitionDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateFormRequest request, CancellationToken ct)
    {
        Result<FormDefinitionDto> result = await _forms.CreateAsync(request, ct);
        return result.ToCreatedResult(HttpContext, $"/api/forms/{result.Value?.Id}");
    }

    [HttpPut("{id:guid}")]
    [Authorize(Permissions.FormWrite)]
    [ProducesResponseType(typeof(ApiResponse<FormDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateFormRequest request,
        CancellationToken ct)
    {
        Result<FormDefinitionDto> result = await _forms.UpdateAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Publishing is its own permission: an admin may be trusted to design forms
    /// without being trusted to put one in front of end users.
    /// </summary>
    [HttpPost("{id:guid}/publish")]
    [Authorize(Permissions.FormPublish)]
    [ProducesResponseType(typeof(ApiResponse<FormDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Publish(Guid id, CancellationToken ct)
    {
        Result<FormDefinitionDto> result = await _forms.PublishAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{id:guid}/revert-to-draft")]
    [Authorize(Permissions.FormPublish)]
    [ProducesResponseType(typeof(ApiResponse<FormDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RevertToDraft(Guid id, CancellationToken ct)
    {
        Result<FormDefinitionDto> result = await _forms.RevertToDraftAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPatch("{id:guid}/active")]
    [Authorize(Permissions.FormWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive(
        Guid id,
        [FromBody] SetActiveRequest request,
        CancellationToken ct)
    {
        Result result = await _forms.SetActiveAsync(id, request.IsActive, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Permissions.FormWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        Result result = await _forms.DeleteAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    // -------------------------------------------------------------- definition

    /// <summary>
    /// The whole form: sections, rows, fields, and dropdown choices already
    /// resolved from master data.
    ///
    /// This single payload is what DynamicFormRenderer draws, for the admin's
    /// preview and for the end user alike. Only form.read is required, because an
    /// ordinary employee must be able to open a form they are allowed to fill in.
    /// </summary>
    [HttpGet("{id:guid}/definition")]
    [Authorize(Permissions.FormRead)]
    [ProducesResponseType(typeof(ApiResponse<FormDefinitionContractDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDefinition(Guid id, CancellationToken ct)
    {
        Result<FormDefinitionContractDto> result = await _structure.GetContractAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>By module and form code, so a deep link survives a re-import.</summary>
    [HttpGet("by-code/{moduleCode}/{formCode}/definition")]
    [Authorize(Permissions.FormRead)]
    [ProducesResponseType(typeof(ApiResponse<FormDefinitionContractDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDefinitionByCode(
        string moduleCode,
        string formCode,
        CancellationToken ct)
    {
        Result<FormDefinitionContractDto> result =
            await _structure.GetContractByCodeAsync(moduleCode, formCode, ct);

        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Replaces the whole structure in one call — exactly what the Phase 4 builder
    /// will PUT when the admin saves. Draft forms only.
    /// </summary>
    [HttpPut("{id:guid}/definition")]
    [Authorize(Permissions.FormWrite)]
    [ProducesResponseType(typeof(ApiResponse<FormDefinitionContractDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveDefinition(
        Guid id,
        [FromBody] SaveFormStructureRequest request,
        CancellationToken ct)
    {
        Result<FormDefinitionContractDto> result =
            await _structure.SaveStructureAsync(id, request, ct);

        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Phase 6. Given a set of answers, returns what the form should look like and
    /// what its calculations come to.
    ///
    /// FormRead rather than FormWrite: this is what an employee's browser calls
    /// while filling a form in, not something only an admin does. It reads a
    /// definition and does arithmetic — it writes nothing and stores nothing.
    /// </summary>
    [HttpPost("{id:guid}/evaluate")]
    [Authorize(Permissions.FormRead)]
    [ProducesResponseType(typeof(ApiResponse<EvaluateResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Evaluate(
        Guid id,
        [FromBody] EvaluateRequest request,
        CancellationToken ct)
    {
        Result<EvaluateResponseDto> result = await _structure.EvaluateAsync(id, request, ct);

        return result.ToActionResult(HttpContext);
    }
}
