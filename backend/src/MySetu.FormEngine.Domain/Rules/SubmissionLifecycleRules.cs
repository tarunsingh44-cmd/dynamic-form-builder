using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Domain.Rules;

/// <summary>
/// What may be done to a submission in each state, and who may see it.
///
/// Pure functions with no dependencies, for the same reason
/// <see cref="FormLifecycleRules"/> is: the service asks it, the API asks it, and
/// Angular asks the API for the answers rather than working them out again. Three
/// implementations of "can I edit this" is three chances to disagree, and the one
/// that disagrees quietly is the one in the browser.
///
/// Phase 7 implements Draft and Submitted. The approval states exist in the enum
/// and are refused here until Phase 8 fills them in — refused loudly, so a bug that
/// tries to reach one is a 409 rather than a silent state change.
/// </summary>
public static class SubmissionLifecycleRules
{
    /// <summary>
    /// The transitions Phase 7 allows.
    ///
    /// Draft to Submitted is handing it in. Submitted back to Draft is reopening it,
    /// which is allowed because the alternative — an operator who mistyped a date
    /// having to file a second incident report — is worse than the audit cost, and
    /// the reopen is written to the history either way.
    /// </summary>
    public static bool CanTransition(SubmissionStatus from, SubmissionStatus to) => (from, to) switch
    {
        (SubmissionStatus.Draft, SubmissionStatus.Submitted) => true,
        (SubmissionStatus.Submitted, SubmissionStatus.Draft) => true,
        (SubmissionStatus.Draft, SubmissionStatus.Cancelled) => true,
        (SubmissionStatus.Submitted, SubmissionStatus.Cancelled) => true,

        // ---- Phase 8. The states the enum has always declared, now reachable.

        // Handed in, and the form has a published route with at least one step that
        // applies. A form with no route stays at Submitted, exactly as before.
        (SubmissionStatus.Submitted, SubmissionStatus.UnderReview) => true,

        (SubmissionStatus.UnderReview, SubmissionStatus.Approved) => true,

        // Sent back for correction. Rejected is an EDITABLE state here, not a dead
        // end — see CanEditAnswers.
        (SubmissionStatus.UnderReview, SubmissionStatus.Rejected) => true,

        // Round two. The author fixed what the approver asked for and hands it in
        // again, keeping the same reference number.
        (SubmissionStatus.Rejected, SubmissionStatus.Submitted) => true,

        // Withdrawing is allowed right up until it is approved. Pulling it back
        // mid-approval is NOT — an approver part-way through a queue should not
        // find the thing they are reading has vanished. Cancel is the honest route
        // and it leaves a line in the history.
        (SubmissionStatus.UnderReview, SubmissionStatus.Cancelled) => true,
        (SubmissionStatus.Rejected, SubmissionStatus.Cancelled) => true,

        _ => false
    };

    public static string? DescribeTransitionFailure(SubmissionStatus from, SubmissionStatus to)
    {
        if (CanTransition(from, to))
        {
            return null;
        }

        if (from == to)
        {
            return $"This submission is already {from}.";
        }

        return from switch
        {
            SubmissionStatus.Cancelled => "A cancelled submission cannot be changed.",
            SubmissionStatus.Approved => "An approved submission is final and cannot be changed.",
            SubmissionStatus.UnderReview when to == SubmissionStatus.Draft =>
                "This submission is with an approver. Cancel it instead, or ask them to send it back.",
            _ => $"A submission cannot move from {from} to {to}."
        };
    }

    /// <summary>
    /// The editable states. Once handed in it is evidence, and editing evidence in
    /// place without a trace is the thing an audit is looking for. Reopening is the
    /// supported route, and it leaves a line in the history.
    ///
    /// Phase 8 adds Rejected, which reads as a contradiction until you remember
    /// what it means here: an approver SENT IT BACK. It is sitting with its author,
    /// waiting to be corrected and handed in again under the same reference number.
    /// Refusing to let them edit it would leave them with a record they can neither
    /// fix nor withdraw.
    /// </summary>
    public static bool CanEditAnswers(SubmissionStatus status)
        => status is SubmissionStatus.Draft or SubmissionStatus.Rejected;

    /// <summary>
    /// Attachments follow the answers: addable while it is editable, frozen after.
    /// </summary>
    public static bool CanChangeAttachments(SubmissionStatus status)
        => CanEditAnswers(status);

    /// <summary>
    /// Only a draft can be deleted outright, and only by its author. Anything
    /// handed in is cancelled instead, which keeps the row and the reason.
    /// </summary>
    /// <summary>
    /// Only a never-submitted draft can be deleted outright, and only by its author.
    /// Anything that has been through an approver — including one they sent back —
    /// is cancelled instead, which keeps the row and the reason.
    /// </summary>
    public static bool CanDelete(SubmissionStatus status) => status == SubmissionStatus.Draft;

    /// <summary>
    /// A draft belongs to the person filling it in and to nobody else — not to a
    /// manager with submission.read.all, not to an administrator.
    ///
    /// This is a judgement, so it is worth stating rather than leaving implicit: a
    /// half-written incident report is a thought in progress, and a manager reading
    /// other people's unfinished thoughts is how a near-miss culture dies. Once it
    /// is submitted, read.all applies normally.
    /// </summary>
    public static bool IsVisibleTo(
        SubmissionStatus status,
        Guid ownerId,
        Guid viewerId,
        bool viewerCanReadAll)
    {
        if (ownerId == viewerId)
        {
            return true;
        }

        // A sent-back submission is back in its author's hands, but it has already
        // been seen by an approver — hiding it again would erase it from the
        // manager's view mid-correction, which is exactly when they want to see it.
        return status != SubmissionStatus.Draft && viewerCanReadAll;
    }

    /// <summary>
    /// A draft is allowed to be incomplete; a submission is not. This is the one
    /// switch that decides whether the answer validator enforces required fields,
    /// and both callers read it from here rather than passing a boolean around.
    /// </summary>
    public static bool RequiresFullValidation(SubmissionStatus target)
        => target != SubmissionStatus.Draft && target != SubmissionStatus.Cancelled;

    /// <summary>
    /// The reference number format: FORMCODE-YYYY-NNNNNN.
    ///
    /// Per form and per year, because that is how a plant files paper — "incident
    /// 42 of 2026" — and because a single global counter tells a competitor how many
    /// incidents you have had, which is the kind of thing that ends up in a tender
    /// document.
    /// </summary>
    public static string FormatReference(string formCode, int year, int sequence)
        => $"{formCode}-{year:D4}-{sequence:D6}";
}
