using MySetu.FormEngine.Domain.Common;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Domain.Workflow;

/// <summary>
/// One step of one submission's approval — the runtime instance of a
/// <see cref="WorkflowStep"/>.
///
/// Every applicable step is created the moment a submission is handed in, not one
/// at a time as the previous finishes. It costs a handful of rows and it buys the
/// thing people actually ask for: the person who filed the report can see the whole
/// route ahead of them, and an auditor can see the route that was NOT taken, because
/// steps whose condition did not hold are recorded as Skipped rather than omitted.
/// </summary>
public class ApprovalTask : AuditableEntity
{
    public Guid SubmissionId { get; set; }

    /// <summary>The step this came from. Kept for traceability back to the route.</summary>
    public Guid WorkflowStepId { get; set; }

    public Guid WorkflowDefinitionId { get; set; }

    /// <summary>
    /// Which attempt this belongs to. 1 for the first submission; 2 after a
    /// send-back and resubmit, and so on.
    ///
    /// Without this, a rejected-and-corrected incident would show two contradictory
    /// sets of approvals on one timeline with no way to tell which belonged to
    /// which attempt. With it, the history reads as rounds — which is how a person
    /// describes it anyway: "it came back once, then went through".
    /// </summary>
    public int Round { get; set; } = 1;

    public int Sequence { get; set; }

    /// <summary>Copied off the step so the task still reads correctly if the route is edited later.</summary>
    public string StepName { get; set; } = string.Empty;

    public ApprovalTaskStatus Status { get; set; } = ApprovalTaskStatus.Waiting;

    public ApproverKind ApproverKind { get; set; }

    /// <summary>Set for a Role step: anyone holding this role may act.</summary>
    public Guid? ApproverRoleId { get; set; }

    /// <summary>
    /// The one person this is assigned to, for a User step or a resolved reporting
    /// manager. Null on a Role step, and null when a manager could not be resolved.
    /// </summary>
    public Guid? AssignedToUserId { get; set; }

    /// <summary>
    /// True when the route asked for somebody the engine could not find — usually a
    /// reporting-manager step for a person with no manager recorded.
    ///
    /// The task is still created. Blocking the submission instead would mean an
    /// incident going unreported because of a gap in an HR record, and that trade is
    /// never worth making. Anyone with the approve permission can clear it, and the
    /// flag is what tells them why it landed in front of them.
    /// </summary>
    public bool IsUnassigned { get; set; }

    /// <summary>Null when the step carries no SLA.</summary>
    public DateTimeOffset? DueAtUtc { get; set; }

    public Guid? DecidedBy { get; set; }

    /// <summary>The decider's name AS IT WAS. Denormalised for the same reason the history is.</summary>
    public string? DecidedByName { get; set; }

    public DateTimeOffset? DecidedAtUtc { get; set; }

    public ApprovalDecision? Decision { get; set; }

    /// <summary>
    /// Phase 10 — decided by somebody who was not on this step, using the "approve any
    /// step" override. Recorded on the task itself so an audit can find every override
    /// with one query rather than by reading comments.
    /// </summary>
    public bool DecidedAsOverride { get; set; }

    public string? Comment { get; set; }

    /// <summary>Why a Skipped step did not apply, in words. For support, and for audits.</summary>
    public string? SkipReason { get; set; }
}
