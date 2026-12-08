using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Domain.Rules;

/// <summary>
/// Who may act on an approval, and what the route does next.
///
/// Pure functions with no dependencies, like every other rules class here. The
/// service asks it, the API asks it, and Angular asks the API for the answers
/// rather than working them out again — because three implementations of "can I
/// approve this" is three chances to disagree, and the one that disagrees quietly
/// is the one in the browser.
/// </summary>
public static class WorkflowRules
{
    /// <summary>
    /// Whether this person can decide this task.
    ///
    /// The order of the checks is the design. Self-approval is refused FIRST, before
    /// any of the reasons a person might otherwise qualify, because it is the one
    /// that matters: a safety officer filing an incident about their own area must
    /// not be the person who signs it off. Holding the role, being named on the
    /// step, and holding the blanket approve permission all lose to it.
    /// </summary>
    /// <param name="submittedBy">Who filed the submission.</param>
    /// <param name="viewerRoleIds">The roles this person holds.</param>
    /// <param name="viewerHasApprovePermission">
    /// submission.approve. It is what lets somebody clear an unassigned task, not a
    /// licence to approve anything.
    /// </param>
    public static bool CanDecide(
        ApprovalTaskStatus status,
        ApproverKind kind,
        Guid? assignedToUserId,
        Guid? approverRoleId,
        bool isUnassigned,
        bool allowSelfApproval,
        Guid submittedBy,
        Guid viewerId,
        IReadOnlyCollection<Guid> viewerRoleIds,
        bool viewerHasApprovePermission)
    {
        if (status != ApprovalTaskStatus.Pending)
        {
            return false;
        }

        if (!allowSelfApproval && viewerId == submittedBy)
        {
            return false;
        }

        // Nobody could be resolved for this step, so anyone trusted to approve may
        // clear it. Without this the submission is stuck for ever because of a gap
        // in an HR record.
        if (isUnassigned)
        {
            return viewerHasApprovePermission;
        }

        if (assignedToUserId is Guid assignee)
        {
            return assignee == viewerId;
        }

        if (kind == ApproverKind.Role && approverRoleId is Guid role)
        {
            return viewerRoleIds.Contains(role);
        }

        return false;
    }

    /// <summary>
    /// Phase 10 — whether somebody holding the "approve any step" override may decide
    /// this task although it is not theirs.
    ///
    /// Only a pending step, and never the submitter's own submission — whatever the
    /// step's self-approval switch says. An override exists so an administrator can
    /// clear a stuck approval; it is not a way to approve your own report.
    /// </summary>
    public static bool CanOverride(
        ApprovalTaskStatus status,
        Guid submittedBy,
        Guid viewerId,
        bool viewerHasOverridePermission)
        => viewerHasOverridePermission
           && status == ApprovalTaskStatus.Pending
           && viewerId != submittedBy;

    /// <summary>
    /// What the submission becomes once a decision lands.
    ///
    /// Null means "no change" — an approval that is not the last one leaves the
    /// submission under review and simply moves the queue along.
    /// </summary>
    public static SubmissionStatus? StatusAfterDecision(
        ApprovalDecision decision,
        bool isLastPendingStep)
        => decision switch
        {
            // Sent back, not thrown away. The author gets it as something they can
            // edit, it keeps its reference number, and round two starts when they
            // resubmit. The alternative — a terminal rejection — makes a corrected
            // incident appear twice in the register, which is worse than it sounds
            // when somebody is counting incidents for a statutory return.
            ApprovalDecision.Rejected => SubmissionStatus.Rejected,

            ApprovalDecision.Approved when isLastPendingStep => SubmissionStatus.Approved,

            _ => null
        };

    /// <summary>
    /// Overdue is computed, never stored.
    ///
    /// A flag written by a nightly job is a flag that is wrong all day and silently
    /// wrong for ever if the job stops. This is correct whenever anybody looks.
    /// </summary>
    public static bool IsOverdue(
        ApprovalTaskStatus status,
        DateTimeOffset? dueAtUtc,
        DateTimeOffset now)
        => status == ApprovalTaskStatus.Pending && dueAtUtc is DateTimeOffset due && due < now;

    /// <summary>
    /// The due date for a task, counting working days.
    ///
    /// Weekends are skipped because an SLA of "two days" agreed in a management
    /// review means two working days, and a permit raised on Friday afternoon that
    /// is overdue by Monday morning teaches people to ignore the flag. Public
    /// holidays are NOT handled: they are per-country, per-state and per-plant, so
    /// doing it properly means a holiday calendar in master data, and doing it
    /// half-properly is worse than not doing it.
    /// </summary>
    public static DateTimeOffset AddWorkingDays(DateTimeOffset from, int days)
    {
        DateTimeOffset result = from;
        int added = 0;

        while (added < days)
        {
            result = result.AddDays(1);

            if (result.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                added++;
            }
        }

        return result;
    }

    /// <summary>
    /// Whether a submission in this state is waiting on somebody.
    /// Used to decide whether editing and cancelling are still on the table.
    /// </summary>
    public static bool IsInApproval(SubmissionStatus status)
        => status == SubmissionStatus.UnderReview;
}
