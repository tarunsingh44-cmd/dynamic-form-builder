using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Application.Workflow;
using MySetu.FormEngine.Application.Workflow.Dtos;

namespace MySetu.FormEngine.Api.Controllers;

/// <summary>
/// An approver's inbox, and the decisions they make from it.
///
/// Gated on submission.approve throughout — but the permission is the door, not the
/// decision. WHICH tasks a caller sees and which of them they may decide is worked
/// out inside the service from the validated token: the roles they hold, whether
/// the task names them, and whether they happen to be the person who filed it.
/// Self-approval is refused there, and no permission overrides it.
/// </summary>
[ApiController]
[Route("api/approvals")]
[Produces("application/json")]
[Authorize]
public sealed class ApprovalsController : ControllerBase
{
    private readonly IApprovalService _approvals;

    public ApprovalsController(IApprovalService approvals) => _approvals = approvals;

    /// <summary>What is waiting on this person, soonest deadline first.</summary>
    [HttpGet]
    [Authorize(Permissions.SubmissionApprove)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<ApprovalInboxItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Inbox(
        [FromQuery] PagedRequest paging,
        [FromQuery] bool overdueOnly,
        [FromQuery] bool all,
        CancellationToken ct)
    {
        // Phase 10 — ?all=true lists every pending step for holders of the override.
        Result<PagedResult<ApprovalInboxItemDto>> result =
            await _approvals.GetInboxAsync(paging, overdueOnly, all, ct);

        return result.ToActionResult(HttpContext);
    }

    /// <summary>The number for the sidebar badge. Deliberately its own tiny endpoint.</summary>
    [HttpGet("count")]
    [Authorize(Permissions.SubmissionApprove)]
    [ProducesResponseType(typeof(ApiResponse<int>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Count(CancellationToken ct)
    {
        Result<int> result = await _approvals.GetPendingCountAsync(ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// The route for one submission, every round of it.
    ///
    /// Gated on read.own rather than approve: the person who filed it needs to see
    /// where it has got to, and they are usually not an approver.
    /// </summary>
    [HttpGet("submission/{submissionId:guid}")]
    [Authorize(Permissions.SubmissionReadOwn)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ApprovalTaskDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ForSubmission(Guid submissionId, CancellationToken ct)
    {
        Result<IReadOnlyList<ApprovalTaskDto>> result =
            await _approvals.GetForSubmissionAsync(submissionId, ct);

        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{taskId:guid}/approve")]
    [Authorize(Permissions.SubmissionApprove)]
    [ProducesResponseType(typeof(ApiResponse<ApprovalTaskDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(
        Guid taskId,
        [FromBody] ApprovalDecisionRequest request,
        CancellationToken ct)
    {
        Result<ApprovalTaskDto> result = await _approvals.ApproveAsync(taskId, request, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Sends it back to its author for correction, with a reason. Not a dead end —
    /// they fix it and hand it in again under the same reference number.
    /// </summary>
    [HttpPost("{taskId:guid}/reject")]
    [Authorize(Permissions.SubmissionApprove)]
    [ProducesResponseType(typeof(ApiResponse<ApprovalTaskDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(
        Guid taskId,
        [FromBody] ApprovalDecisionRequest request,
        CancellationToken ct)
    {
        Result<ApprovalTaskDto> result = await _approvals.RejectAsync(taskId, request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("{taskId:guid}/reassign")]
    [Authorize(Permissions.SubmissionApprove)]
    [ProducesResponseType(typeof(ApiResponse<ApprovalTaskDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reassign(
        Guid taskId,
        [FromBody] ReassignRequest request,
        CancellationToken ct)
    {
        Result<ApprovalTaskDto> result = await _approvals.ReassignAsync(taskId, request, ct);
        return result.ToActionResult(HttpContext);
    }
}
