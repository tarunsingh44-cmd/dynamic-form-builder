using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Application.Workflow;
using MySetu.FormEngine.Application.Workflow.Dtos;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Domain.Submissions;
using MySetu.FormEngine.Domain.Workflow;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Workflow;

/// <summary>
/// The runtime half of Phase 8: starting a route, and acting on what it produces.
///
/// Every rule about who may act lives in <see cref="WorkflowRules"/> and is asked,
/// never re-implemented here. Every child entity is added through its DbSet and
/// never through a navigation — see the note on AddEvent in SubmissionService for
/// what happens otherwise.
/// </summary>
public sealed class ApprovalService : IApprovalService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public ApprovalService(AppDbContext db, ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    // --------------------------------------------------------------- starting

    public async Task<SubmissionStatus?> StartAsync(
        FormSubmission submission,
        FormDefinitionContractDto form,
        IReadOnlyDictionary<string, object?> answers,
        IReadOnlyDictionary<string, string?> calculated,
        CancellationToken ct = default)
    {
        WorkflowDefinition? workflow = await _db.WorkflowDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                w => w.FormId == submission.FormId
                     && w.Status == FormStatus.Published
                     && w.IsActive,
                ct);

        if (workflow is null)
        {
            // No route. The submission parks at Submitted, exactly as it did in
            // Phase 7 — which is why Phase 8 changes nothing about forms that were
            // working yesterday.
            return null;
        }

        List<WorkflowStep> steps = await _db.WorkflowSteps
            .AsNoTracking()
            .Where(s => s.WorkflowDefinitionId == workflow.Id && !s.IsRetired)
            .OrderBy(s => s.Sequence)
            .ToListAsync(ct);

        if (steps.Count == 0)
        {
            return null;
        }

        // The route is decided against the SAME text view of the answers the form's
        // own rules were evaluated against — calculated values folded in. A step
        // that routes on the risk score reads the score the engine worked out, not
        // the one the browser sent.
        Dictionary<string, string?> text =
            FormEvaluator.ReadAnswersAsText(form, answers, calculated);

        IReadOnlyList<WorkflowPlanner.PlannedStep> planned =
            WorkflowPlanner.Plan(steps.Select(ToStepDto).ToList(), text);

        if (WorkflowPlanner.NothingToDo(planned))
        {
            // Every step was conditional and none of the conditions held. The
            // submission stays at Submitted rather than being auto-approved:
            // "Approved" against a record no human looked at is precisely what an
            // auditor hunts for.
            return null;
        }

        int round = await NextRoundAsync(submission.Id, ct);

        bool firstPendingAssigned = false;

        foreach (WorkflowPlanner.PlannedStep step in planned)
        {
            ApprovalTask task = new()
            {
                SubmissionId = submission.Id,
                WorkflowStepId = step.StepId,
                WorkflowDefinitionId = workflow.Id,
                Round = round,
                Sequence = step.Sequence,
                StepName = step.Name,
                ApproverKind = step.ApproverKind,
                ApproverRoleId = step.ApproverRoleId
            };

            if (!step.Applies)
            {
                task.Status = ApprovalTaskStatus.Skipped;
                task.SkipReason = step.SkipReason;
                _db.ApprovalTasks.Add(task);
                continue;
            }

            await ResolveApproverAsync(task, step, submission.SubmittedBy, text, ct);

            // Only the first applicable step starts Pending. The rest are Waiting:
            // visible on the timeline so the author can see the whole route ahead
            // of them, but in nobody's inbox.
            if (!firstPendingAssigned)
            {
                task.Status = ApprovalTaskStatus.Pending;
                task.DueAtUtc = step.SlaDays is int days
                    ? WorkflowRules.AddWorkingDays(_clock.UtcNow, days)
                    : null;

                firstPendingAssigned = true;
            }
            else
            {
                task.Status = ApprovalTaskStatus.Waiting;
            }

            _db.ApprovalTasks.Add(task);
        }

        return SubmissionStatus.UnderReview;
    }

    public async Task CancelOutstandingAsync(Guid submissionId, string reason, CancellationToken ct = default)
    {
        List<ApprovalTask> outstanding = await _db.ApprovalTasks
            .Where(t => t.SubmissionId == submissionId
                        && (t.Status == ApprovalTaskStatus.Pending
                            || t.Status == ApprovalTaskStatus.Waiting))
            .ToListAsync(ct);

        foreach (ApprovalTask task in outstanding)
        {
            task.Status = ApprovalTaskStatus.Cancelled;
            task.SkipReason = reason;
        }
    }

    // ------------------------------------------------------------------ inbox

    public async Task<Result<PagedResult<ApprovalInboxItemDto>>> GetInboxAsync(
        PagedRequest paging,
        bool includeOverdueOnly,
        bool allPending = false,
        CancellationToken ct = default)
    {
        Guid viewer = _currentUser.RequireUserId();
        List<Guid> roleIds = await ViewerRoleIdsAsync(viewer, ct);
        bool canApprove = _currentUser.HasPermission(Permissions.SubmissionApprove);

        // Phase 10 — the override holder's "all pending" view. Anybody else asking
        // for it gets their own inbox, exactly as before.
        bool everything = allPending && _currentUser.HasPermission(Permissions.SubmissionApproveAny);

        IQueryable<ApprovalTask> source = _db.ApprovalTasks
            .AsNoTracking()
            .Where(t => t.Status == ApprovalTaskStatus.Pending);

        if (everything)
        {
            // Every pending step except the viewer's own submissions, which an
            // override never decides.
            source = source.Where(t =>
                !_db.FormSubmissions.Any(s => s.Id == t.SubmissionId && s.SubmittedBy == viewer));
        }
        else
        {
            source = source.Where(t => t.AssignedToUserId == viewer
                        || (t.ApproverRoleId != null && roleIds.Contains(t.ApproverRoleId.Value))
                        || (t.IsUnassigned && canApprove));

            // Your own submissions are not waiting on you: you cannot approve them unless
            // the step explicitly allows it. Listing them anyway gives a Safety Officer
            // who files incidents an inbox full of records with no button on them. The
            // same filter is on the count below — the two must not disagree.
            source = source.Where(t =>
                !_db.FormSubmissions.Any(s => s.Id == t.SubmissionId && s.SubmittedBy == viewer)
                || _db.WorkflowSteps.Any(w => w.Id == t.WorkflowStepId && w.AllowSelfApproval));
        }

        DateTimeOffset now = _clock.UtcNow;

        if (includeOverdueOnly)
        {
            source = source.Where(t => t.DueAtUtc != null && t.DueAtUtc < now);
        }

        int total = await source.CountAsync(ct);

        var rows = await source
            .OrderBy(t => t.DueAtUtc == null)
            .ThenBy(t => t.DueAtUtc)
            .ThenByDescending(t => t.CreatedAtUtc)
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .Select(t => new
            {
                TaskId = t.Id,
                t.SubmissionId,
                t.StepName,
                t.Sequence,
                t.Round,
                t.DueAtUtc,
                t.IsUnassigned,
                t.AssignedToUserId,
                t.ApproverRoleId,
                Submission = _db.FormSubmissions
                    .Where(s => s.Id == t.SubmissionId)
                    .Select(s => new
                    {
                        s.ReferenceNumber,
                        s.Title,
                        s.SubmittedBy,
                        s.SubmittedAtUtc,
                        s.FormId,
                        s.ModuleId
                    })
                    .FirstOrDefault()
            })
            .ToListAsync(ct);

        // The names, in two queries rather than per row. An inbox of fifty tasks
        // should not be fifty round trips.
        Guid[] formIds = rows.Select(r => r.Submission!.FormId).Distinct().ToArray();
        Guid[] moduleIds = rows.Select(r => r.Submission!.ModuleId).Distinct().ToArray();
        Guid[] userIds = rows.Select(r => r.Submission!.SubmittedBy).Distinct().ToArray();

        Dictionary<Guid, string> forms = await _db.FormDefinitions.AsNoTracking()
            .Where(f => formIds.Contains(f.Id))
            .ToDictionaryAsync(f => f.Id, f => f.Name, ct);

        Dictionary<Guid, (string Name, string Code)> modules = await _db.Modules.AsNoTracking()
            .Where(m => moduleIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => new ValueTuple<string, string>(m.Name, m.Code), ct);

        Dictionary<Guid, string> users = await _db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        List<ApprovalInboxItemDto> items = rows.Select(row => new ApprovalInboxItemDto
        {
            TaskId = row.TaskId,
            SubmissionId = row.SubmissionId,
            ReferenceNumber = row.Submission?.ReferenceNumber ?? string.Empty,
            Title = row.Submission?.Title,
            FormName = forms.GetValueOrDefault(row.Submission!.FormId, string.Empty),
            ModuleName = modules.TryGetValue(row.Submission!.ModuleId, out var module) ? module.Name : string.Empty,
            ModuleCode = modules.TryGetValue(row.Submission!.ModuleId, out var code) ? code.Code : string.Empty,
            StepName = row.StepName,
            Sequence = row.Sequence,
            Round = row.Round,
            SubmittedByName = users.GetValueOrDefault(row.Submission!.SubmittedBy, string.Empty),
            SubmittedAtUtc = row.Submission?.SubmittedAtUtc,
            DueAtUtc = row.DueAtUtc,
            IsOverdue = WorkflowRules.IsOverdue(ApprovalTaskStatus.Pending, row.DueAtUtc, now),
            IsUnassigned = row.IsUnassigned,
            IsYours = row.AssignedToUserId == viewer
                      || (row.ApproverRoleId is Guid role && roleIds.Contains(role))
                      || (row.IsUnassigned && canApprove)
        }).ToList();

        return Result.Success(new PagedResult<ApprovalInboxItemDto>(
            items, total, paging.Page, paging.PageSize));
    }

    public async Task<Result<int>> GetPendingCountAsync(CancellationToken ct = default)
    {
        Guid viewer = _currentUser.RequireUserId();
        List<Guid> roleIds = await ViewerRoleIdsAsync(viewer, ct);
        bool canApprove = _currentUser.HasPermission(Permissions.SubmissionApprove);

        int count = await _db.ApprovalTasks
            .AsNoTracking()
            // Same exclusion as the inbox: your own submissions are not waiting on you.
            .Where(t =>
                !_db.FormSubmissions.Any(s => s.Id == t.SubmissionId && s.SubmittedBy == viewer)
                || _db.WorkflowSteps.Any(w => w.Id == t.WorkflowStepId && w.AllowSelfApproval))
            .CountAsync(t => t.Status == ApprovalTaskStatus.Pending
                             && (t.AssignedToUserId == viewer
                                 || (t.ApproverRoleId != null && roleIds.Contains(t.ApproverRoleId.Value))
                                 || (t.IsUnassigned && canApprove)), ct);

        return Result.Success(count);
    }

    public async Task<Result<IReadOnlyList<ApprovalTaskDto>>> GetForSubmissionAsync(
        Guid submissionId,
        CancellationToken ct = default)
    {
        FormSubmission? submission = await _db.FormSubmissions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == submissionId, ct);

        if (submission is null)
        {
            return Result<IReadOnlyList<ApprovalTaskDto>>.Failure(
                new AppError("not_found", "That submission was not found.", ErrorKind.NotFound));
        }

        // The same rule as the record itself, plus "it is on your desk". Without
        // this, anybody who could sign in could read the route of any submission
        // whose id they had — who decided each step, and the reason given for
        // sending it back. "Not found" rather than "forbidden", as for the record.
        Guid viewer = _currentUser.RequireUserId();

        bool visible = SubmissionLifecycleRules.IsVisibleTo(
                           submission.Status,
                           submission.SubmittedBy,
                           viewer,
                           _currentUser.HasPermission(Permissions.SubmissionReadAll))
                       || (submission.Status != SubmissionStatus.Draft
                           && await IsCallerOnRouteAsync(submission.Id, ct));

        if (!visible)
        {
            return Result<IReadOnlyList<ApprovalTaskDto>>.Failure(
                new AppError("not_found", "That submission was not found.", ErrorKind.NotFound));
        }

        List<ApprovalTask> tasks = await _db.ApprovalTasks
            .AsNoTracking()
            .Where(t => t.SubmissionId == submissionId)
            .OrderBy(t => t.Round)
            .ThenBy(t => t.Sequence)
            .ToListAsync(ct);

        IReadOnlyList<ApprovalTaskDto> dtos = await ToDtosAsync(tasks, submission.SubmittedBy, ct);

        return Result.Success(dtos);
    }

    public async Task<bool> IsCallerOnRouteAsync(Guid submissionId, CancellationToken ct = default)
    {
        Guid viewer = _currentUser.RequireUserId();
        List<Guid> roleIds = await ViewerRoleIdsAsync(viewer, ct);
        bool canApprove = _currentUser.HasPermission(Permissions.SubmissionApprove);

        // Phase 10 — an override holder may decide any pending step, so may read any
        // submission that has one.
        if (_currentUser.HasPermission(Permissions.SubmissionApproveAny)
            && await _db.ApprovalTasks.AsNoTracking().AnyAsync(
                t => t.SubmissionId == submissionId && t.Status == ApprovalTaskStatus.Pending, ct))
        {
            return true;
        }

        // Open steps (Pending or Waiting) that would land on this person, or any step
        // they decided. Skipped and Cancelled steps grant nothing: a route that was
        // not taken is not a reason to read somebody's incident report.
        return await _db.ApprovalTasks
            .AsNoTracking()
            .AnyAsync(t => t.SubmissionId == submissionId
                           && (t.DecidedBy == viewer
                               || ((t.Status == ApprovalTaskStatus.Pending
                                    || t.Status == ApprovalTaskStatus.Waiting)
                                   && (t.AssignedToUserId == viewer
                                       || (t.ApproverRoleId != null
                                           && roleIds.Contains(t.ApproverRoleId.Value))
                                       || (t.IsUnassigned && canApprove)))),
                      ct);
    }

    // -------------------------------------------------------------- decisions

    public Task<Result<ApprovalTaskDto>> ApproveAsync(
        Guid taskId,
        ApprovalDecisionRequest request,
        CancellationToken ct = default)
        => DecideAsync(taskId, ApprovalDecision.Approved, request.Comment, ct);

    public Task<Result<ApprovalTaskDto>> RejectAsync(
        Guid taskId,
        ApprovalDecisionRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Comment))
        {
            // A rejection with no reason is useless to the person who has to fix it,
            // and it is the single most common complaint about approval systems.
            return Task.FromResult(Result<ApprovalTaskDto>.Failure(new AppError(
                "reason_required",
                "Say what needs correcting. The person who filed this sees your comment and nothing else.",
                ErrorKind.Validation,
                new Dictionary<string, string[]> { ["comment"] = ["A reason is required when sending a submission back."] })));
        }

        return DecideAsync(taskId, ApprovalDecision.Rejected, request.Comment, ct);
    }

    private async Task<Result<ApprovalTaskDto>> DecideAsync(
        Guid taskId,
        ApprovalDecision decision,
        string? comment,
        CancellationToken ct)
    {
        Guid viewer = _currentUser.RequireUserId();

        ApprovalTask? task = await _db.ApprovalTasks.FirstOrDefaultAsync(t => t.Id == taskId, ct);

        if (task is null)
        {
            return NotFound();
        }

        FormSubmission? submission = await _db.FormSubmissions
            .FirstOrDefaultAsync(s => s.Id == task.SubmissionId, ct);

        if (submission is null)
        {
            return NotFound();
        }

        bool allowSelf = await _db.WorkflowSteps
            .AsNoTracking()
            .Where(s => s.Id == task.WorkflowStepId)
            .Select(s => s.AllowSelfApproval)
            .FirstOrDefaultAsync(ct);

        List<Guid> roleIds = await ViewerRoleIdsAsync(viewer, ct);

        bool allowed = WorkflowRules.CanDecide(
            task.Status,
            task.ApproverKind,
            task.AssignedToUserId,
            task.ApproverRoleId,
            task.IsUnassigned,
            allowSelf,
            submission.SubmittedBy,
            viewer,
            roleIds,
            _currentUser.HasPermission(Permissions.SubmissionApprove));

        // Phase 10 — not theirs, but they hold the override. Recorded as one.
        bool viaOverride = !allowed && WorkflowRules.CanOverride(
            task.Status,
            submission.SubmittedBy,
            viewer,
            _currentUser.HasPermission(Permissions.SubmissionApproveAny));

        if (!allowed && !viaOverride)
        {
            return Result<ApprovalTaskDto>.Failure(new AppError(
                "forbidden",
                task.Status != ApprovalTaskStatus.Pending
                    ? $"This step is already {task.Status} and cannot be decided again."
                    : viewer == submission.SubmittedBy
                        ? "You cannot approve your own submission."
                        : "This approval is not yours to decide.",
                ErrorKind.Forbidden));
        }

        string actorName = await ActorNameAsync(viewer, ct);
        DateTimeOffset now = _clock.UtcNow;

        task.Status = decision == ApprovalDecision.Approved
            ? ApprovalTaskStatus.Approved
            : ApprovalTaskStatus.Rejected;

        task.Decision = decision;
        task.DecidedBy = viewer;
        task.DecidedByName = actorName;
        task.DecidedAtUtc = now;
        task.Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        task.DecidedAsOverride = viaOverride;

        // The history line says it was an override, in words, for anybody reading
        // the record later — not only for somebody querying the flag.
        string? note = viaOverride
            ? $"Decided as an override (step was not on {actorName}'s desk)." + (task.Comment is null ? "" : $" {task.Comment}")
            : task.Comment;

        if (decision == ApprovalDecision.Rejected)
        {
            await CancelOutstandingAsync(
                submission.Id,
                $"Sent back at step {task.Sequence} ({task.StepName}).",
                ct);

            submission.Status = SubmissionStatus.Rejected;

            AddSubmissionEvent(submission, SubmissionEventType.Rejected,
                SubmissionStatus.UnderReview, SubmissionStatus.Rejected,
                viewer, actorName, note);
        }
        else
        {
            ApprovalTask? next = await _db.ApprovalTasks
                .Where(t => t.SubmissionId == submission.Id
                            && t.Round == task.Round
                            && t.Status == ApprovalTaskStatus.Waiting)
                .OrderBy(t => t.Sequence)
                .FirstOrDefaultAsync(ct);

            if (next is null)
            {
                submission.Status = SubmissionStatus.Approved;

                AddSubmissionEvent(submission, SubmissionEventType.Approved,
                    SubmissionStatus.UnderReview, SubmissionStatus.Approved,
                    viewer, actorName, note);
            }
            else
            {
                next.Status = ApprovalTaskStatus.Pending;

                int? sla = await _db.WorkflowSteps
                    .AsNoTracking()
                    .Where(s => s.Id == next.WorkflowStepId)
                    .Select(s => s.SlaDays)
                    .FirstOrDefaultAsync(ct);

                // The clock on a step starts when the step does, not when the
                // submission was filed. Otherwise a four-step route with a two-day
                // SLA each is overdue at step three before anybody has seen it.
                next.DueAtUtc = sla is int days ? WorkflowRules.AddWorkingDays(now, days) : null;

                AddSubmissionEvent(submission, SubmissionEventType.Approved,
                    null, null, viewer, actorName,
                    $"{task.StepName} approved. Now with {next.StepName}."
                    + (viaOverride ? " Decided as an override." : ""));
            }
        }

        await _db.SaveChangesAsync(ct);

        IReadOnlyList<ApprovalTaskDto> dtos = await ToDtosAsync([task], submission.SubmittedBy, ct);

        return Result.Success(dtos[0]);
    }

    public async Task<Result<ApprovalTaskDto>> ReassignAsync(
        Guid taskId,
        ReassignRequest request,
        CancellationToken ct = default)
    {
        Guid viewer = _currentUser.RequireUserId();

        ApprovalTask? task = await _db.ApprovalTasks.FirstOrDefaultAsync(t => t.Id == taskId, ct);

        if (task is null)
        {
            return NotFound();
        }

        if (task.Status != ApprovalTaskStatus.Pending)
        {
            return Result<ApprovalTaskDto>.Failure(new AppError(
                "not_pending",
                $"This step is {task.Status} and cannot be reassigned.",
                ErrorKind.Conflict));
        }

        FormSubmission? submission = await _db.FormSubmissions
            .FirstOrDefaultAsync(s => s.Id == task.SubmissionId, ct);

        if (submission is null)
        {
            return NotFound();
        }

        // Handing your own approval to somebody else is a decision about the route,
        // so it needs the approve permission — being the current assignee is not
        // enough on its own to remove yourself from an audit trail.
        if (!_currentUser.HasPermission(Permissions.SubmissionApprove) &&
            task.AssignedToUserId != viewer)
        {
            return Result<ApprovalTaskDto>.Failure(new AppError(
                "forbidden", "This approval is not yours to reassign.", ErrorKind.Forbidden));
        }

        if (request.ToUserId == submission.SubmittedBy)
        {
            return Result<ApprovalTaskDto>.Failure(new AppError(
                "self_approval",
                "That person filed this submission, so they cannot approve it.",
                ErrorKind.Validation));
        }

        bool exists = await _db.Users.AnyAsync(u => u.Id == request.ToUserId && u.IsActive, ct);

        if (!exists)
        {
            return Result<ApprovalTaskDto>.Failure(new AppError(
                "not_found", "That person was not found, or is not active.", ErrorKind.NotFound));
        }

        string actorName = await ActorNameAsync(viewer, ct);
        string toName = await ActorNameAsync(request.ToUserId, ct);

        task.AssignedToUserId = request.ToUserId;
        task.ApproverRoleId = null;
        task.ApproverKind = ApproverKind.User;
        task.IsUnassigned = false;

        AddSubmissionEvent(submission, SubmissionEventType.SentForApproval, null, null,
            viewer, actorName,
            $"{task.StepName} reassigned to {toName}." +
            (string.IsNullOrWhiteSpace(request.Reason) ? "" : $" {request.Reason.Trim()}"));

        await _db.SaveChangesAsync(ct);

        IReadOnlyList<ApprovalTaskDto> dtos = await ToDtosAsync([task], submission.SubmittedBy, ct);

        return Result.Success(dtos[0]);
    }

    // ----------------------------------------------------------------- shared

    /// <summary>
    /// Works out who this task belongs to, and records honestly when it cannot.
    /// </summary>
    private async Task ResolveApproverAsync(
        ApprovalTask task,
        WorkflowPlanner.PlannedStep step,
        Guid submittedBy,
        IReadOnlyDictionary<string, string?> answers,
        CancellationToken ct)
    {
        switch (step.ApproverKind)
        {
            // Phase 10 — whoever the submitter chose in a User field. Resolved now,
            // like a reporting manager: changing the answer later does not move an
            // approval that is already in somebody's queue. Nobody chosen, or somebody
            // who has since left, leaves it for any approver — never stuck.
            case ApproverKind.FieldUser:
            {
                Guid? chosen = null;

                if (step.ApproverFieldName is string fieldName
                    && answers.GetValueOrDefault(fieldName) is string text
                    && Guid.TryParse(text, out Guid person)
                    && await _db.Users.AsNoTracking().AnyAsync(u => u.Id == person && u.IsActive, ct))
                {
                    chosen = person;
                }

                task.AssignedToUserId = chosen;
                task.IsUnassigned = chosen is null;
                break;
            }

            case ApproverKind.User:
                task.AssignedToUserId = step.ApproverUserId;
                task.IsUnassigned = step.ApproverUserId is null;
                break;

            case ApproverKind.ReportingManager:
            {
                Guid? manager = await _db.Users
                    .AsNoTracking()
                    .Where(u => u.Id == submittedBy)
                    .Select(u => u.ManagerId)
                    .FirstOrDefaultAsync(ct);

                task.AssignedToUserId = manager;

                // No manager on the account. The task is still created and anyone
                // with the approve permission can clear it. Blocking instead would
                // mean an incident going unreported because of a gap in an HR
                // record, and that trade is never worth making.
                task.IsUnassigned = manager is null;
                break;
            }

            case ApproverKind.Role:
                task.IsUnassigned = step.ApproverRoleId is null;
                break;
        }

        // The person who filed it cannot be the person who signs it off, unless the
        // route explicitly says otherwise. Rather than auto-approving or blocking,
        // the task is left for somebody else to pick up — and the flag is what
        // tells them why.
        if (!step.AllowSelfApproval && task.AssignedToUserId == submittedBy)
        {
            task.AssignedToUserId = null;
            task.IsUnassigned = true;
        }
    }

    private async Task<int> NextRoundAsync(Guid submissionId, CancellationToken ct)
    {
        int last = await _db.ApprovalTasks
            .AsNoTracking()
            .Where(t => t.SubmissionId == submissionId)
            .Select(t => (int?)t.Round)
            .MaxAsync(ct) ?? 0;

        return last + 1;
    }

    private async Task<List<Guid>> ViewerRoleIdsAsync(Guid viewer, CancellationToken ct)
        => await _db.UserRoles
            .AsNoTracking()
            .Where(ur => ur.UserId == viewer)
            .Select(ur => ur.RoleId)
            .ToListAsync(ct);

    private async Task<IReadOnlyList<ApprovalTaskDto>> ToDtosAsync(
        IReadOnlyList<ApprovalTask> tasks,
        Guid submittedBy,
        CancellationToken ct)
    {
        if (tasks.Count == 0)
        {
            return [];
        }

        Guid viewer = _currentUser.UserId ?? Guid.Empty;
        List<Guid> roleIds = await ViewerRoleIdsAsync(viewer, ct);
        bool canApprove = _currentUser.HasPermission(Permissions.SubmissionApprove);
        bool canOverride = _currentUser.HasPermission(Permissions.SubmissionApproveAny);
        DateTimeOffset now = _clock.UtcNow;

        Guid[] stepIds = tasks.Select(t => t.WorkflowStepId).Distinct().ToArray();

        Dictionary<Guid, WorkflowStep> steps = await _db.WorkflowSteps
            .AsNoTracking()
            .Where(s => stepIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);

        Guid[] roleRefs = tasks.Where(t => t.ApproverRoleId.HasValue)
            .Select(t => t.ApproverRoleId!.Value).Distinct().ToArray();

        Dictionary<Guid, string> roleNames = await _db.Roles
            .AsNoTracking()
            .Where(r => roleRefs.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Name ?? string.Empty, ct);

        Guid[] userRefs = tasks.Where(t => t.AssignedToUserId.HasValue)
            .Select(t => t.AssignedToUserId!.Value).Distinct().ToArray();

        Dictionary<Guid, string> userNames = await _db.Users
            .AsNoTracking()
            .Where(u => userRefs.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return tasks.Select(task =>
        {
            steps.TryGetValue(task.WorkflowStepId, out WorkflowStep? step);

            // Computed here, for THIS caller, every time. Angular renders it and
            // never works it out for itself.
            bool yours = WorkflowRules.CanDecide(
                task.Status,
                task.ApproverKind,
                task.AssignedToUserId,
                task.ApproverRoleId,
                task.IsUnassigned,
                step?.AllowSelfApproval ?? false,
                submittedBy,
                viewer,
                roleIds,
                canApprove);

            bool asOverride = !yours && WorkflowRules.CanOverride(task.Status, submittedBy, viewer, canOverride);

            return new ApprovalTaskDto
            {
                Id = task.Id,
                SubmissionId = task.SubmissionId,
                Round = task.Round,
                Sequence = task.Sequence,
                StepName = task.StepName,
                Instructions = step?.Instructions,
                Status = task.Status,
                ApproverKind = task.ApproverKind,
                ApproverLabel = Describe(task, roleNames, userNames),
                IsUnassigned = task.IsUnassigned,
                DueAtUtc = task.DueAtUtc,
                IsOverdue = WorkflowRules.IsOverdue(task.Status, task.DueAtUtc, now),
                DecidedByName = task.DecidedByName,
                DecidedAtUtc = task.DecidedAtUtc,
                Decision = task.Decision,
                Comment = task.Comment,
                SkipReason = task.SkipReason,

                CanDecide = yours || asOverride,
                CanDecideAsOverride = asOverride,
                DecidedAsOverride = task.DecidedAsOverride
            };
        }).ToList();
    }

    private static string Describe(
        ApprovalTask task,
        IReadOnlyDictionary<Guid, string> roleNames,
        IReadOnlyDictionary<Guid, string> userNames)
    {
        if (task.IsUnassigned)
        {
            return task.ApproverKind switch
            {
                ApproverKind.ReportingManager => "No reporting manager on file — any approver",
                ApproverKind.FieldUser => "Nobody chosen on the form — any approver",
                _ => "Unassigned — any approver"
            };
        }

        if (task.AssignedToUserId is Guid user)
        {
            return userNames.GetValueOrDefault(user, "Unknown");
        }

        if (task.ApproverRoleId is Guid role)
        {
            return roleNames.GetValueOrDefault(role, "Unknown role");
        }

        return "Unassigned";
    }

    /// <summary>
    /// Added through the DbSet, never through submission.Events — see the note on
    /// SubmissionService.AddEvent for the failure that causes.
    /// </summary>
    private void AddSubmissionEvent(
        FormSubmission submission,
        SubmissionEventType type,
        SubmissionStatus? from,
        SubmissionStatus? to,
        Guid actor,
        string actorName,
        string? detail)
    {
        _db.SubmissionEvents.Add(new SubmissionEvent
        {
            SubmissionId = submission.Id,
            EventType = type,
            FromStatus = from,
            ToStatus = to,
            ActorId = actor,
            ActorName = actorName,
            OccurredAtUtc = _clock.UtcNow,
            Detail = detail
        });
    }

    private async Task<string> ActorNameAsync(Guid actor, CancellationToken ct)
        => await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == actor)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync(ct)
           ?? _currentUser.UserName
           ?? "Unknown";

    private static WorkflowStepDto ToStepDto(WorkflowStep step) => new()
    {
        Id = step.Id,
        Sequence = step.Sequence,
        Name = step.Name,
        Instructions = step.Instructions,
        ApproverKind = step.ApproverKind,
        ApproverRoleId = step.ApproverRoleId,
        ApproverUserId = step.ApproverUserId,
        ApproverFieldName = step.ApproverFieldName,
        SlaDays = step.SlaDays,
        AllowSelfApproval = step.AllowSelfApproval,
        Condition = string.IsNullOrWhiteSpace(step.ConditionJson)
            ? null
            : JsonSerializer.Deserialize<ConditionGroupDto>(step.ConditionJson, Json)
    };

    private static Result<ApprovalTaskDto> NotFound()
        => Result<ApprovalTaskDto>.Failure(
            new AppError("not_found", "That approval was not found.", ErrorKind.NotFound));
}
