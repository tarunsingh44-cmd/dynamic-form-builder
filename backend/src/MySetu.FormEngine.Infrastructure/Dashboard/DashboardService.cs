using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Dashboard;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Application.Workflow;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Dashboard;

/// <summary>
/// Phase 10 — the home page's statistics.
///
/// Every block is gated on a PERMISSION the caller holds, never on a role name, and
/// every number is worked out here rather than in the browser — the same rule the
/// rest of the engine keeps: Angular draws what it is given.
///
/// The queries are deliberately plain (counts, group-by-key, and a list of dates
/// folded into months in memory) so they translate the same on every provider and
/// stay cheap on a register of a few hundred thousand rows.
/// </summary>
public sealed class DashboardService : IDashboardService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly IApprovalService _approvals;

    public DashboardService(
        AppDbContext db,
        ICurrentUser currentUser,
        IDateTimeProvider clock,
        IApprovalService approvals)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
        _approvals = approvals;
    }

    public async Task<Result<DashboardDto>> GetAsync(CancellationToken ct = default)
    {
        Guid me = _currentUser.RequireUserId();
        DateTimeOffset now = _clock.UtcNow;

        DashboardDto dashboard = new() { GeneratedAtUtc = now };

        if (_currentUser.HasPermission(Permissions.SubmissionCreate)
            || _currentUser.HasPermission(Permissions.SubmissionReadOwn))
        {
            dashboard.Mine = await MineAsync(me, ct);
        }

        if (_currentUser.HasPermission(Permissions.SubmissionApprove))
        {
            dashboard.Approvals = await ApprovalsAsync(me, now, ct);
        }

        if (_currentUser.HasPermission(Permissions.SubmissionReadAll))
        {
            dashboard.Organisation = await OrganisationAsync(now, ct);
        }

        if (_currentUser.HasPermission(Permissions.ModuleWrite)
            || _currentUser.HasPermission(Permissions.FormWrite)
            || _currentUser.HasPermission(Permissions.WorkflowWrite)
            || _currentUser.HasPermission(Permissions.UserRead))
        {
            dashboard.Configuration = await ConfigurationAsync(ct);
        }

        return Result.Success(dashboard);
    }

    // ------------------------------------------------------------------ mine

    private async Task<MyWorkStatsDto> MineAsync(Guid me, CancellationToken ct)
    {
        var byStatus = await _db.FormSubmissions
            .AsNoTracking()
            .Where(s => s.SubmittedBy == me)
            .GroupBy(s => s.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int Count(params SubmissionStatus[] statuses)
            => byStatus.Where(x => statuses.Contains(x.Status)).Sum(x => x.Count);

        var recent = await _db.FormSubmissions
            .AsNoTracking()
            .Where(s => s.SubmittedBy == me)
            .OrderByDescending(s => s.ModifiedAtUtc ?? s.CreatedAtUtc)
            .Take(5)
            .Select(s => new
            {
                s.Id,
                s.ReferenceNumber,
                s.Title,
                s.FormId,
                s.Status,
                UpdatedAtUtc = s.ModifiedAtUtc ?? s.CreatedAtUtc
            })
            .ToListAsync(ct);

        Guid[] formIds = recent.Select(r => r.FormId).Distinct().ToArray();

        Dictionary<Guid, string> formNames = await _db.FormDefinitions
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(f => formIds.Contains(f.Id))
            .ToDictionaryAsync(f => f.Id, f => f.Name, ct);

        return new MyWorkStatsDto
        {
            Drafts = Count(SubmissionStatus.Draft),
            InReview = Count(SubmissionStatus.Submitted, SubmissionStatus.UnderReview),
            Approved = Count(SubmissionStatus.Approved),
            Returned = Count(SubmissionStatus.Rejected),
            Total = byStatus.Where(x => x.Status != SubmissionStatus.Cancelled).Sum(x => x.Count),
            Recent = recent.Select(r => new RecentSubmissionDto
            {
                Id = r.Id,
                ReferenceNumber = r.ReferenceNumber,
                Title = r.Title,
                FormName = formNames.GetValueOrDefault(r.FormId, string.Empty),
                Status = r.Status,
                UpdatedAtUtc = r.UpdatedAtUtc
            }).ToList()
        };
    }

    // ------------------------------------------------------------- approvals

    private async Task<ApproverStatsDto> ApprovalsAsync(Guid me, DateTimeOffset now, CancellationToken ct)
    {
        // The inbox's own rules, asked rather than re-implemented, so the tile and
        // the inbox can never disagree about what is waiting on you.
        Result<int> pending = await _approvals.GetPendingCountAsync(ct);

        Result<PagedResult<Application.Workflow.Dtos.ApprovalInboxItemDto>> overdue =
            await _approvals.GetInboxAsync(new PagedRequest { Page = 1, PageSize = 1 }, true, false, ct);

        DateTimeOffset since = now.AddDays(-30);

        var decided = await _db.ApprovalTasks
            .AsNoTracking()
            .Where(t => t.DecidedBy == me && t.DecidedAtUtc >= since && t.Decision != null)
            .GroupBy(t => t.Decision)
            .Select(g => new { Decision = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        ApproverStatsDto stats = new()
        {
            PendingForYou = pending.Succeeded ? pending.Value : 0,
            OverdueForYou = overdue.Succeeded ? overdue.Value!.TotalCount : 0,
            ApprovedLast30Days = decided.Where(d => d.Decision == ApprovalDecision.Approved).Sum(d => d.Count),
            ReturnedLast30Days = decided.Where(d => d.Decision == ApprovalDecision.Rejected).Sum(d => d.Count)
        };

        if (_currentUser.HasPermission(Permissions.SubmissionApproveAny))
        {
            stats.PendingEverywhere = await _db.ApprovalTasks
                .AsNoTracking()
                .CountAsync(t => t.Status == ApprovalTaskStatus.Pending, ct);
        }

        return stats;
    }

    // ---------------------------------------------------------- organisation

    private async Task<OrganisationStatsDto> OrganisationAsync(DateTimeOffset now, CancellationToken ct)
    {
        DateTimeOffset monthStart = new(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset lastMonthStart = monthStart.AddMonths(-1);
        DateTimeOffset trendStart = monthStart.AddMonths(-5);
        DateTimeOffset window = now.AddDays(-90);

        IQueryable<Domain.Submissions.FormSubmission> filed = _db.FormSubmissions
            .AsNoTracking()
            .Where(s => s.Status != SubmissionStatus.Draft);

        var byStatus = await filed
            .GroupBy(s => s.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var byModule = await filed
            .Where(s => s.SubmittedAtUtc >= window)
            .GroupBy(s => s.ModuleId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToListAsync(ct);

        var byForm = await filed
            .Where(s => s.SubmittedAtUtc >= window)
            .GroupBy(s => s.FormId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToListAsync(ct);

        // Dates only, folded into months here: plain to translate, and six months
        // of submission dates is a small list.
        List<DateTimeOffset?> dates = await filed
            .Where(s => s.SubmittedAtUtc >= trendStart)
            .Select(s => s.SubmittedAtUtc)
            .ToListAsync(ct);

        // Fully approved, with an approval landing this month — the last one did.
        int approvedThisMonth = await _db.FormSubmissions
            .AsNoTracking()
            .CountAsync(s => s.Status == SubmissionStatus.Approved
                             && _db.ApprovalTasks.Any(t => t.SubmissionId == s.Id
                                                           && t.Decision == ApprovalDecision.Approved
                                                           && t.DecidedAtUtc >= monthStart), ct);

        int overdueApprovals = await _db.ApprovalTasks
            .AsNoTracking()
            .CountAsync(t => t.Status == ApprovalTaskStatus.Pending && t.DueAtUtc != null && t.DueAtUtc < now, ct);

        Guid[] moduleIds = byModule.Select(m => m.Id).ToArray();
        Dictionary<Guid, string> moduleNames = await _db.Modules
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(m => moduleIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.Name, ct);

        Guid[] formIds = byForm.Select(f => f.Id).ToArray();
        Dictionary<Guid, string> formNames = await _db.FormDefinitions
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(f => formIds.Contains(f.Id))
            .ToDictionaryAsync(f => f.Id, f => f.Name, ct);

        List<CountDto> trend = [];

        for (int i = 0; i < 6; i++)
        {
            DateTimeOffset start = trendStart.AddMonths(i);
            DateTimeOffset end = start.AddMonths(1);

            trend.Add(new CountDto
            {
                Key = start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                Label = start.ToString("MMM yyyy", CultureInfo.InvariantCulture),
                Count = dates.Count(d => d >= start && d < end)
            });
        }

        return new OrganisationStatsDto
        {
            SubmittedThisMonth = dates.Count(d => d >= monthStart),
            SubmittedLastMonth = dates.Count(d => d >= lastMonthStart && d < monthStart),
            UnderReview = byStatus.Where(s => s.Status == SubmissionStatus.UnderReview).Sum(s => s.Count),
            ApprovedThisMonth = approvedThisMonth,
            OverdueApprovals = overdueApprovals,
            ByStatus = byStatus
                .OrderBy(s => s.Status)
                .Select(s => new CountDto
                {
                    Key = JsonNamingPolicy.CamelCase.ConvertName(s.Status.ToString()),
                    Label = s.Status.ToString(),
                    Count = s.Count
                })
                .ToList(),
            ByModule = byModule
                .Select(m => new CountDto
                {
                    Key = m.Id.ToString(),
                    Label = moduleNames.GetValueOrDefault(m.Id, "Unknown module"),
                    Count = m.Count
                })
                .ToList(),
            TopForms = byForm
                .Select(f => new CountDto
                {
                    Key = f.Id.ToString(),
                    Label = formNames.GetValueOrDefault(f.Id, "Unknown form"),
                    Count = f.Count
                })
                .ToList(),
            Trend = trend
        };
    }

    // --------------------------------------------------------- configuration

    private async Task<ConfigurationStatsDto> ConfigurationAsync(CancellationToken ct)
        => new()
        {
            Modules = await _db.Modules.AsNoTracking().CountAsync(m => m.IsActive, ct),
            PublishedForms = await _db.FormDefinitions.AsNoTracking()
                .CountAsync(f => f.Status == FormStatus.Published, ct),
            DraftForms = await _db.FormDefinitions.AsNoTracking()
                .CountAsync(f => f.Status == FormStatus.Draft, ct),
            PublishedWorkflows = await _db.WorkflowDefinitions.AsNoTracking()
                .CountAsync(w => w.Status == FormStatus.Published && w.IsActive, ct),
            MasterLists = await _db.Masters.AsNoTracking().CountAsync(m => m.IsActive, ct),
            ActiveUsers = await _db.Users.AsNoTracking().CountAsync(u => u.IsActive, ct)
        };
}
