namespace MySetu.FormEngine.Domain.Enums;

/// <summary>
/// How a step decides who may approve it.
///
/// Three kinds, and the restraint matters. Every additional kind is a new way for a
/// workflow to become unroutable at 3am, and these three cover every approval route
/// in the EHS reference set: "the Safety Officer", "Suhas specifically", "whoever
/// the person reports to".
///
/// Stored as text, like every other enum here — a configuration table gets read by
/// people.
/// </summary>
public enum ApproverKind
{
    /// <summary>
    /// Anyone holding a role. The role is a row in the roles table, so an admin can
    /// create "Plant Head" at runtime and route to it without a deployment — which
    /// is the whole point.
    /// </summary>
    Role = 0,

    /// <summary>One named person. Brittle by nature: if they leave, the step needs editing.</summary>
    User = 1,

    /// <summary>
    /// Whoever the submitter reports to, resolved when the task is created.
    ///
    /// Resolved at creation rather than at read: if somebody's manager changes next
    /// month, the approval that is already sitting in a queue stays with the person
    /// it was actually given to. An approval trail that silently re-points is not a
    /// trail.
    /// </summary>
    ReportingManager = 2,

    /// <summary>
    /// Phase 10 — whoever the submitter chose in a User field on the form: "the
    /// responsible person", "the area owner". Resolved when the task is created, like
    /// a reporting manager, and for the same reason.
    /// </summary>
    FieldUser = 3
}

/// <summary>
/// Where one step of one submission's approval has got to.
///
/// Waiting and Pending are deliberately different. Every applicable step is
/// materialised the moment a submission is handed in, so the person filling it in
/// can see the whole route ahead of them — "Safety Officer, then Plant Head" —
/// rather than discovering step two after step one finishes.
/// </summary>
public enum ApprovalTaskStatus
{
    /// <summary>Its turn has not come. Visible on the timeline, not in anyone's inbox.</summary>
    Waiting = 0,

    /// <summary>Its turn. This is what an inbox lists.</summary>
    Pending = 1,

    Approved = 2,

    /// <summary>
    /// Sent back. The submission returns to the author as an editable draft; the
    /// remaining steps of this round are cancelled.
    /// </summary>
    Rejected = 3,

    /// <summary>
    /// Its condition did not hold for this submission, so it never applied. Recorded
    /// rather than omitted: "why did this not go to the Plant Head?" deserves an
    /// answer on the record.
    /// </summary>
    Skipped = 4,

    /// <summary>A later step abandoned because an earlier one sent the submission back.</summary>
    Cancelled = 5
}

/// <summary>What an approver did. The verb on the history line.</summary>
public enum ApprovalDecision
{
    Approved = 0,

    /// <summary>Sent back for correction. Not terminal — see ApprovalTaskStatus.Rejected.</summary>
    Rejected = 1,

    /// <summary>Handed to someone else without deciding.</summary>
    Reassigned = 2
}
