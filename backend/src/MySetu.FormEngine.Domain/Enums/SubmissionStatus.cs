namespace MySetu.FormEngine.Domain.Enums;

/// <summary>
/// Where a submission is in its life.
///
/// Every state a submission will ever have is declared here, including the three
/// that only Phase 8's approval engine can reach. Declaring them now rather than
/// later is deliberate: the column, the index and the client's status filter are
/// all written once, and adding approval does not mean a migration that rewrites
/// every stored value.
///
/// What Phase 7 will actually DO is narrower than this enum — see
/// <see cref="Rules.SubmissionLifecycleRules"/>, which is the only thing that
/// decides whether a transition is allowed.
///
/// Stored as text, like every other enum in the engine: a support engineer reading
/// the table sees 'Submitted', not '1'.
/// </summary>
public enum SubmissionStatus
{
    /// <summary>
    /// Saved but not handed in. Visible only to the person filling it, editable,
    /// and deliberately NOT validated in full — a draft is allowed to be
    /// incomplete, which is the entire point of having one.
    /// </summary>
    Draft = 0,

    /// <summary>
    /// Handed in. Validated in full against the published definition, and frozen
    /// unless someone with the right to do so reopens it.
    /// </summary>
    Submitted = 1,

    /// <summary>Phase 8: an approver has it. Not reachable in Phase 7.</summary>
    UnderReview = 2,

    /// <summary>Phase 8: every step approved. Not reachable in Phase 7.</summary>
    Approved = 3,

    /// <summary>Phase 8: sent back or refused. Not reachable in Phase 7.</summary>
    Rejected = 4,

    /// <summary>
    /// Withdrawn by its author before anyone acted on it. Kept rather than deleted,
    /// because "this incident report was cancelled" is itself a fact worth having.
    /// </summary>
    Cancelled = 5
}

/// <summary>
/// What happened to a submission. One row per event, append-only — this is the
/// history the user sees and the audit trail an auditor asks for.
///
/// Phase 8 adds its approval events to this same enum and the same table, because
/// "sent for approval" and "saved a draft" belong on one timeline, not two.
/// </summary>
public enum SubmissionEventType
{
    Created = 0,
    DraftSaved = 1,
    Submitted = 2,
    Reopened = 3,
    Cancelled = 4,
    AttachmentAdded = 5,
    AttachmentRemoved = 6,

    /// <summary>Phase 8.</summary>
    SentForApproval = 7,

    /// <summary>Phase 8.</summary>
    Approved = 8,

    /// <summary>Phase 8.</summary>
    Rejected = 9
}
