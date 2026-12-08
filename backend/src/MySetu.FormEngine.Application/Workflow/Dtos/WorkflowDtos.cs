using System.ComponentModel.DataAnnotations;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Application.Workflow.Dtos;

// ---------------------------------------------------------------------------
// CONFIGURATION — what an admin builds
// ---------------------------------------------------------------------------

public sealed class WorkflowDefinitionDto
{
    public Guid Id { get; set; }
    public Guid FormId { get; set; }
    public string FormCode { get; set; } = string.Empty;
    public string FormName { get; set; } = string.Empty;
    public string ModuleName { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    public FormStatus Status { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }

    /// <summary>Computed server-side from the lifecycle rules. The toolbar obeys, never derives.</summary>
    public bool CanEditSteps { get; set; }
    public bool CanPublish { get; set; }
    public bool CanRevertToDraft { get; set; }

    public List<WorkflowStepDto> Steps { get; set; } = [];

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }
}

public sealed class WorkflowStepDto
{
    public Guid Id { get; set; }
    public int Sequence { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Instructions { get; set; }

    public ApproverKind ApproverKind { get; set; }

    public Guid? ApproverRoleId { get; set; }

    /// <summary>Resolved for display, so the builder does not need a second lookup.</summary>
    public string? ApproverRoleName { get; set; }

    public Guid? ApproverUserId { get; set; }
    public string? ApproverUserName { get; set; }

    /// <summary>Phase 10 — for FieldUser: the User field on the form whose answer approves.</summary>
    public string? ApproverFieldName { get; set; }

    public int? SlaDays { get; set; }
    public bool AllowSelfApproval { get; set; }

    /// <summary>When this step applies, or null for always. The Phase 6 condition shape.</summary>
    public ConditionGroupDto? Condition { get; set; }
}

public sealed class CreateWorkflowRequest
{
    [Required]
    public Guid FormId { get; set; }

    [Required, MaxLength(50)]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }
}

public sealed class UpdateWorkflowRequest
{
    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// The steps, replaced wholesale — the same shape and the same reason as a form's
/// structure. Reordering and deleting become trivial, and a partial update cannot
/// leave a route with a gap in it.
/// </summary>
public sealed class SaveWorkflowStepsRequest
{
    public List<SaveWorkflowStepRequest> Steps { get; set; } = [];
}

public sealed class SaveWorkflowStepRequest
{
    [Range(1, 999)]
    public int Sequence { get; set; }

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string? Instructions { get; set; }

    public ApproverKind ApproverKind { get; set; }

    public Guid? ApproverRoleId { get; set; }
    public Guid? ApproverUserId { get; set; }

    /// <summary>Phase 10 — for FieldUser: the User field whose answer is the approver.</summary>
    [MaxLength(64)]
    public string? ApproverFieldName { get; set; }

    [Range(1, 365)]
    public int? SlaDays { get; set; }

    public bool AllowSelfApproval { get; set; }

    public ConditionGroupDto? Condition { get; set; }
}

public sealed class WorkflowQuery
{
    public Guid? FormId { get; set; }
    public Guid? ModuleId { get; set; }
    public FormStatus? Status { get; set; }
}

/// <summary>A role or a user the step editor can choose from. Both come from the database.</summary>
public sealed class ApproverOptionDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Detail { get; set; }
}

// ---------------------------------------------------------------------------
// RUNTIME — what an approver sees
// ---------------------------------------------------------------------------

public sealed class ApprovalTaskDto
{
    public Guid Id { get; set; }
    public Guid SubmissionId { get; set; }

    public int Round { get; set; }
    public int Sequence { get; set; }
    public string StepName { get; set; } = string.Empty;
    public string? Instructions { get; set; }

    public ApprovalTaskStatus Status { get; set; }
    public ApproverKind ApproverKind { get; set; }

    public string? ApproverLabel { get; set; }
    public bool IsUnassigned { get; set; }

    public DateTimeOffset? DueAtUtc { get; set; }
    public bool IsOverdue { get; set; }

    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public ApprovalDecision? Decision { get; set; }
    public string? Comment { get; set; }
    public string? SkipReason { get; set; }

    /// <summary>Whether THIS caller may decide it. Computed server-side, every time.</summary>
    public bool CanDecide { get; set; }

    /// <summary>
    /// Phase 10 — true when this caller may decide it ONLY through the "approve any
    /// step" override. The screen says so before they press the button.
    /// </summary>
    public bool CanDecideAsOverride { get; set; }

    /// <summary>Phase 10 — it was decided through the override.</summary>
    public bool DecidedAsOverride { get; set; }
}

/// <summary>One line in an approver's inbox. Carries enough to triage without opening it.</summary>
public sealed class ApprovalInboxItemDto
{
    public Guid TaskId { get; set; }
    public Guid SubmissionId { get; set; }
    public string ReferenceNumber { get; set; } = string.Empty;
    public string? Title { get; set; }

    public string FormName { get; set; } = string.Empty;
    public string ModuleName { get; set; } = string.Empty;
    public string ModuleCode { get; set; } = string.Empty;

    public string StepName { get; set; } = string.Empty;
    public int Sequence { get; set; }
    public int Round { get; set; }

    public string SubmittedByName { get; set; } = string.Empty;
    public DateTimeOffset? SubmittedAtUtc { get; set; }

    public DateTimeOffset? DueAtUtc { get; set; }
    public bool IsOverdue { get; set; }
    public bool IsUnassigned { get; set; }

    /// <summary>
    /// Phase 10 — in the "all pending" view: false when the step is somebody else's
    /// and this caller would decide it as an override.
    /// </summary>
    public bool IsYours { get; set; } = true;
}

public sealed class ApprovalDecisionRequest
{
    /// <summary>
    /// A rejection without a reason is useless to the person who has to fix it, so
    /// the service refuses one. Approving with no comment is fine.
    /// </summary>
    [MaxLength(2000)]
    public string? Comment { get; set; }
}

public sealed class ReassignRequest
{
    [Required]
    public Guid ToUserId { get; set; }

    [MaxLength(500)]
    public string? Reason { get; set; }
}
