using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Application.Dashboard;

/// <summary>
/// Phase 10 — the home page's numbers, worked out on the server for THIS caller.
///
/// Each block is present only when the caller's permissions allow it, and absent
/// otherwise: an employee gets their own records, an approver also gets their
/// queue, somebody who can read the whole register also gets the organisation's
/// picture. The screen draws whatever blocks arrive. Nothing is decided by role
/// NAME — only by permission — so a role an admin creates tomorrow gets the right
/// dashboard without a change here.
/// </summary>
public sealed class DashboardDto
{
    public DateTimeOffset GeneratedAtUtc { get; set; }

    /// <summary>Holders of submission.create or submission.read.own.</summary>
    public MyWorkStatsDto? Mine { get; set; }

    /// <summary>Holders of submission.approve.</summary>
    public ApproverStatsDto? Approvals { get; set; }

    /// <summary>Holders of submission.read.all.</summary>
    public OrganisationStatsDto? Organisation { get; set; }

    /// <summary>Holders of any configuration or user-administration permission.</summary>
    public ConfigurationStatsDto? Configuration { get; set; }
}

public sealed class MyWorkStatsDto
{
    public int Drafts { get; set; }
    public int InReview { get; set; }
    public int Approved { get; set; }
    public int Returned { get; set; }
    public int Total { get; set; }
    public List<RecentSubmissionDto> Recent { get; set; } = [];
}

public sealed class RecentSubmissionDto
{
    public Guid Id { get; set; }
    public string? ReferenceNumber { get; set; }
    public string? Title { get; set; }
    public string FormName { get; set; } = string.Empty;
    public SubmissionStatus Status { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class ApproverStatsDto
{
    public int PendingForYou { get; set; }
    public int OverdueForYou { get; set; }
    public int ApprovedLast30Days { get; set; }
    public int ReturnedLast30Days { get; set; }

    /// <summary>Holders of the override: every pending step in the system.</summary>
    public int? PendingEverywhere { get; set; }
}

public sealed class OrganisationStatsDto
{
    public int SubmittedThisMonth { get; set; }
    public int SubmittedLastMonth { get; set; }
    public int UnderReview { get; set; }
    public int ApprovedThisMonth { get; set; }
    public int OverdueApprovals { get; set; }

    /// <summary>Every non-draft record, by status.</summary>
    public List<CountDto> ByStatus { get; set; } = [];

    /// <summary>The last 90 days, by module, most first.</summary>
    public List<CountDto> ByModule { get; set; } = [];

    /// <summary>The last 90 days, the five busiest forms.</summary>
    public List<CountDto> TopForms { get; set; } = [];

    /// <summary>Submitted per month, the last six months, oldest first. Label is yyyy-MM.</summary>
    public List<CountDto> Trend { get; set; } = [];
}

public sealed class ConfigurationStatsDto
{
    public int Modules { get; set; }
    public int PublishedForms { get; set; }
    public int DraftForms { get; set; }
    public int PublishedWorkflows { get; set; }
    public int MasterLists { get; set; }
    public int ActiveUsers { get; set; }
}

public sealed class CountDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int Count { get; set; }
}

public interface IDashboardService
{
    Task<Result<DashboardDto>> GetAsync(CancellationToken ct = default);
}
