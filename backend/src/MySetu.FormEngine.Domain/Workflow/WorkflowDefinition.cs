using MySetu.FormEngine.Domain.Common;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Domain.Workflow;

/// <summary>
/// The approval route for one form, configured by an admin.
///
/// One workflow per form, and it is optional. A form with no published workflow
/// behaves exactly as it did in Phase 7: submitting parks the record at Submitted
/// and nothing else happens. That is deliberate — a near-miss card that needs no
/// sign-off should not be forced through one, and it means Phase 8 changes nothing
/// about forms that were working yesterday.
///
/// Draft/Published, like a form definition and for the same reason: editing the
/// route under approvals that are already in flight would change the rules
/// mid-game. Publishing is what makes a route live, and a submission keeps the
/// route it started under.
/// </summary>
public class WorkflowDefinition : AuditableEntity
{
    public Guid FormId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public FormStatus Status { get; set; } = FormStatus.Draft;

    public bool IsActive { get; set; } = true;

    public DateTimeOffset? PublishedAtUtc { get; set; }

    public Guid? PublishedBy { get; set; }

    public ICollection<WorkflowStep> Steps { get; set; } = [];
}

/// <summary>
/// One approval in the route: who signs, when, and whether this submission needs
/// them at all.
///
/// <see cref="Sequence"/> is the order. Phase 8 runs steps strictly one after
/// another, but the column is a number rather than a boolean chain precisely so
/// that "two steps share a sequence and both must sign" can be added later without
/// migrating a single stored workflow.
/// </summary>
public class WorkflowStep : AuditedEntity
{
    public Guid WorkflowDefinitionId { get; set; }

    /// <summary>Position in the route, ascending. Gaps are allowed and ignored.</summary>
    public int Sequence { get; set; }

    /// <summary>What the approver sees as the name of their task: "Safety review".</summary>
    public string Name { get; set; } = string.Empty;

    public string? Instructions { get; set; }

    public ApproverKind ApproverKind { get; set; }

    /// <summary>Set when <see cref="ApproverKind"/> is Role.</summary>
    public Guid? ApproverRoleId { get; set; }

    /// <summary>Set when <see cref="ApproverKind"/> is User.</summary>
    public Guid? ApproverUserId { get; set; }

    /// <summary>
    /// Phase 10 — set when <see cref="ApproverKind"/> is FieldUser: the name of the
    /// User field on the form whose answer is the approver.
    /// </summary>
    public string? ApproverFieldName { get; set; }

    /// <summary>
    /// Working days allowed before the task counts as overdue. Null means no clock.
    ///
    /// Overdue is computed when the task is read rather than written by a background
    /// job. The MVP has no scheduler, and a flag that is correct whenever anybody
    /// looks at it is worth more than a nightly sweep that can silently stop.
    /// </summary>
    public int? SlaDays { get; set; }

    /// <summary>
    /// When this step applies, as a Phase 6 condition tree, or null for "always".
    ///
    /// Reusing the rule engine rather than inventing a routing language is the
    /// single biggest decision in this phase. An admin who has written "show the
    /// injury section when the incident type is an injury" already knows how to
    /// write "route to the Plant Head when the risk score is above 15", and both
    /// are evaluated by the same code against the same answers.
    /// </summary>
    public string? ConditionJson { get; set; }

    /// <summary>
    /// Whether the author may be their own approver on this step.
    ///
    /// False by default, and that default is the safety-critical one: a safety
    /// officer filing an incident about their own area must not be the person who
    /// signs it off. When the resolved approver IS the submitter and this is false,
    /// the step is left unassigned for any other approver to pick up rather than
    /// being quietly auto-approved.
    /// </summary>
    public bool AllowSelfApproval { get; set; }

    /// <summary>
    /// Phase 9 — a step taken out of the route after approvals were created from it.
    ///
    /// Saving a route replaces its steps. A step that no approval ever used is simply
    /// deleted; one that approvals point at is kept and marked retired instead,
    /// because those approvals still read it — its self-approval switch, its
    /// instructions, the time allowed for the step after it. That is what "approvals
    /// already in flight keep the route they started under" means in practice.
    ///
    /// Retired steps are invisible to the route: not shown in the designer, not
    /// planned for new submissions, not counted when publishing.
    /// </summary>
    public bool IsRetired { get; set; }

    public WorkflowDefinition? WorkflowDefinition { get; set; }
}
