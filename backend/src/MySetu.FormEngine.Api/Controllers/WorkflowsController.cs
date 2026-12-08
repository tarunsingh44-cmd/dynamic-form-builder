using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Application.Workflow;
using MySetu.FormEngine.Application.Workflow.Dtos;

namespace MySetu.FormEngine.Api.Controllers;

/// <summary>
/// Approval routes, for every form in the product.
///
/// One controller, like the others. Adding a sixth EHS module adds nothing here —
/// a route is rows in workflow_definitions and workflow_steps, created through
/// these endpoints by an admin who never touches code.
/// </summary>
[ApiController]
[Route("api/workflows")]
[Produces("application/json")]
[Authorize]
public sealed class WorkflowsController : ControllerBase
{
    private readonly IWorkflowService _workflows;

    public WorkflowsController(IWorkflowService workflows) => _workflows = workflows;

    [HttpGet]
    [Authorize(Permissions.WorkflowRead)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<WorkflowDefinitionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(
        [FromQuery] PagedRequest paging,
        [FromQuery] WorkflowQuery query,
        CancellationToken ct)
    {
        Result<PagedResult<WorkflowDefinitionDto>> result =
            await _workflows.SearchAsync(paging, query, ct);

        return result.ToActionResult(HttpContext);
    }

    [HttpGet("{id:guid}")]
    [Authorize(Permissions.WorkflowRead)]
    [ProducesResponseType(typeof(ApiResponse<WorkflowDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        Result<WorkflowDefinitionDto> result = await _workflows.GetAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// The route for a form, or null when it has none.
    ///
    /// Null is a success, not a 404: most forms need no approval, and the builder
    /// shows "no workflow yet" rather than an error page.
    /// </summary>
    [HttpGet("by-form/{formId:guid}")]
    [Authorize(Permissions.WorkflowRead)]
    [ProducesResponseType(typeof(ApiResponse<WorkflowDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetForForm(Guid formId, CancellationToken ct)
    {
        Result<WorkflowDefinitionDto?> result = await _workflows.GetForFormAsync(formId, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost]
    [Authorize(Permissions.WorkflowWrite)]
    [ProducesResponseType(typeof(ApiResponse<WorkflowDefinitionDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        [FromBody] CreateWorkflowRequest request,
        CancellationToken ct)
    {
        Result<WorkflowDefinitionDto> result = await _workflows.CreateAsync(request, ct);
        return result.ToCreatedResult(HttpContext, $"/api/workflows/{result.Value?.Id}");
    }

    [HttpPut("{id:guid}")]
    [Authorize(Permissions.WorkflowWrite)]
    [ProducesResponseType(typeof(ApiResponse<WorkflowDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateWorkflowRequest request,
        CancellationToken ct)
    {
        Result<WorkflowDefinitionDto> result = await _workflows.UpdateAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>Replaces every step in one call — the same shape as saving a form's structure.</summary>
    [HttpPut("{id:guid}/steps")]
    [Authorize(Permissions.WorkflowWrite)]
    [ProducesResponseType(typeof(ApiResponse<WorkflowDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveSteps(
        Guid id,
        [FromBody] SaveWorkflowStepsRequest request,
        CancellationToken ct)
    {
        Result<WorkflowDefinitionDto> result = await _workflows.SaveStepsAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{id:guid}/publish")]
    [Authorize(Permissions.WorkflowWrite)]
    [ProducesResponseType(typeof(ApiResponse<WorkflowDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Publish(Guid id, CancellationToken ct)
    {
        Result<WorkflowDefinitionDto> result = await _workflows.PublishAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{id:guid}/revert-to-draft")]
    [Authorize(Permissions.WorkflowWrite)]
    [ProducesResponseType(typeof(ApiResponse<WorkflowDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RevertToDraft(Guid id, CancellationToken ct)
    {
        Result<WorkflowDefinitionDto> result = await _workflows.RevertToDraftAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Permissions.WorkflowWrite)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        Result result = await _workflows.DeleteAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// The roles a step can approve by. From the roles table — Angular never carries
    /// a hard-coded role list, which is what lets an admin create "Plant Head" at
    /// runtime and route to it.
    /// </summary>
    [HttpGet("approver-options/roles")]
    [Authorize(Permissions.WorkflowRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApproverOptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RoleOptions(CancellationToken ct)
    {
        Result<IReadOnlyList<ApproverOptionDto>> result = await _workflows.GetRoleOptionsAsync(ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpGet("approver-options/users")]
    [Authorize(Permissions.WorkflowRead)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApproverOptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UserOptions(
        [FromQuery] string? search,
        CancellationToken ct)
    {
        Result<IReadOnlyList<ApproverOptionDto>> result =
            await _workflows.GetUserOptionsAsync(search, ct);

        return result.ToActionResult(HttpContext);
    }
}
