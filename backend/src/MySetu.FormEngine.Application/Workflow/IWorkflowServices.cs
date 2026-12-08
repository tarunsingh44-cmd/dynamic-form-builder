using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Workflow.Dtos;

namespace MySetu.FormEngine.Application.Workflow;

/// <summary>
/// The admin surface: building and publishing approval routes.
///
/// One service for every form in the product. There is no IncidentApprovalService,
/// and configuring a sixth EHS module adds nothing here.
/// </summary>
public interface IWorkflowService
{
    Task<Result<PagedResult<WorkflowDefinitionDto>>> SearchAsync(
        PagedRequest paging,
        WorkflowQuery query,
        CancellationToken ct = default);

    Task<Result<WorkflowDefinitionDto>> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>The route for a form, or a not-found when it has none. Null is a valid answer.</summary>
    Task<Result<WorkflowDefinitionDto?>> GetForFormAsync(Guid formId, CancellationToken ct = default);

    Task<Result<WorkflowDefinitionDto>> CreateAsync(
        CreateWorkflowRequest request,
        CancellationToken ct = default);

    Task<Result<WorkflowDefinitionDto>> UpdateAsync(
        Guid id,
        UpdateWorkflowRequest request,
        CancellationToken ct = default);

    /// <summary>Replaces every step in one call, validated against the form first.</summary>
    Task<Result<WorkflowDefinitionDto>> SaveStepsAsync(
        Guid id,
        SaveWorkflowStepsRequest request,
        CancellationToken ct = default);

    Task<Result<WorkflowDefinitionDto>> PublishAsync(Guid id, CancellationToken ct = default);

    Task<Result<WorkflowDefinitionDto>> RevertToDraftAsync(Guid id, CancellationToken ct = default);

    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// The roles and people a step can be pointed at. Both come from the database —
    /// no role name is ever written into the client.
    /// </summary>
    Task<Result<IReadOnlyList<ApproverOptionDto>>> GetRoleOptionsAsync(CancellationToken ct = default);

    Task<Result<IReadOnlyList<ApproverOptionDto>>> GetUserOptionsAsync(
        string? search,
        CancellationToken ct = default);
}

/// <summary>
/// The runtime surface: starting a route and deciding on the tasks it produces.
///
/// Kept apart from <see cref="IWorkflowService"/> because they have different
/// audiences and different permissions — an admin configures routes, an approver
/// acts on them, and very often those are not the same person.
/// </summary>
public interface IApprovalService
{
    /// <summary>
    /// Starts the route for a submission that has just been handed in.
    ///
    /// Returns the status the submission should take: UnderReview when at least one
    /// step applies, or null to leave it at Submitted — which is what happens when
    /// the form has no published route, or when every step was conditional and none
    /// of the conditions held. It deliberately does NOT auto-approve: "Approved"
    /// against a record no human looked at is exactly what an auditor hunts for.
    ///
    /// Called from inside the submission service's transaction, and it does not
    /// save — the caller does, once, so the tasks and the submission commit
    /// together or not at all.
    /// </summary>
    Task<Domain.Enums.SubmissionStatus?> StartAsync(
        Domain.Submissions.FormSubmission submission,
        Configuration.Dtos.FormDefinitionContractDto form,
        IReadOnlyDictionary<string, object?> answers,
        IReadOnlyDictionary<string, string?> calculated,
        CancellationToken ct = default);

    /// <summary>
    /// Abandons every task still outstanding for a submission — used when it is
    /// cancelled, and when a send-back closes out the round.
    /// </summary>
    Task CancelOutstandingAsync(Guid submissionId, string reason, CancellationToken ct = default);

    /// <param name="allPending">
    /// Phase 10 — every pending step in the system rather than only this caller's.
    /// Honoured only for holders of the "approve any step" override; ignored otherwise.
    /// </param>
    Task<Result<PagedResult<ApprovalInboxItemDto>>> GetInboxAsync(
        PagedRequest paging,
        bool includeOverdueOnly,
        bool allPending = false,
        CancellationToken ct = default);

    /// <summary>How many tasks are waiting on this person. For the sidebar badge.</summary>
    Task<Result<int>> GetPendingCountAsync(CancellationToken ct = default);

    /// <summary>Every task for one submission, in order, across every round.</summary>
    Task<Result<IReadOnlyList<ApprovalTaskDto>>> GetForSubmissionAsync(
        Guid submissionId,
        CancellationToken ct = default);

    /// <summary>
    /// Whether the signed-in person is on this submission's route: a step still open
    /// names them, names a role they hold, or is unassigned and they may approve —
    /// or they already decided one of its steps.
    ///
    /// This is what lets an approver read the record they are being asked to sign
    /// without holding submission.read.all for the whole register.
    /// </summary>
    Task<bool> IsCallerOnRouteAsync(Guid submissionId, CancellationToken ct = default);

    Task<Result<ApprovalTaskDto>> ApproveAsync(
        Guid taskId,
        ApprovalDecisionRequest request,
        CancellationToken ct = default);

    /// <summary>Sends it back to its author for correction. A reason is required.</summary>
    Task<Result<ApprovalTaskDto>> RejectAsync(
        Guid taskId,
        ApprovalDecisionRequest request,
        CancellationToken ct = default);

    Task<Result<ApprovalTaskDto>> ReassignAsync(
        Guid taskId,
        ReassignRequest request,
        CancellationToken ct = default);
}
