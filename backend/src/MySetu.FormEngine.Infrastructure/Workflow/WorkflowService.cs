using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Application.Workflow;
using MySetu.FormEngine.Application.Workflow.Dtos;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Domain.Workflow;
using MySetu.FormEngine.Infrastructure.Configuration;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Workflow;

/// <summary>
/// The admin half of Phase 8: building and publishing approval routes.
///
/// It reads exactly like <c>FormStructureService</c> on purpose — draft, edit the
/// steps wholesale, publish, and the same lifecycle rules decide what is allowed in
/// each state. An admin who has published a form already knows how to publish a
/// route.
/// </summary>
public sealed class WorkflowService : IWorkflowService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly IFormStructureService _structures;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public WorkflowService(
        AppDbContext db,
        IFormStructureService structures,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _db = db;
        _structures = structures;
        _currentUser = currentUser;
        _clock = clock;
    }

    // ------------------------------------------------------------------- read

    public async Task<Result<PagedResult<WorkflowDefinitionDto>>> SearchAsync(
        PagedRequest paging,
        WorkflowQuery query,
        CancellationToken ct = default)
    {
        IQueryable<WorkflowDefinition> source = _db.WorkflowDefinitions.AsNoTracking();

        if (query.FormId is Guid formId)
        {
            source = source.Where(w => w.FormId == formId);
        }

        if (query.Status is FormStatus status)
        {
            source = source.Where(w => w.Status == status);
        }

        if (query.ModuleId is Guid moduleId)
        {
            source = source.Where(w => _db.FormDefinitions
                .Any(f => f.Id == w.FormId && f.ModuleId == moduleId));
        }

        if (!string.IsNullOrWhiteSpace(paging.Search))
        {
            // Phase 12A — lower-cased and matched with LIKE on lower(column): case-insensitive
            // on every database, where ILIKE was PostgreSQL only.
            string term = $"%{paging.Search.Trim().ToLowerInvariant()}%";
            source = source.Where(w => EF.Functions.Like(w.Name.ToLower(), term)
                                       || EF.Functions.Like(w.Code.ToLower(), term));
        }

        int total = await source.CountAsync(ct);

        List<Guid> ids = await source
            .OrderBy(w => w.Name)
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .Select(w => w.Id)
            .ToListAsync(ct);

        List<WorkflowDefinitionDto> items = [];

        foreach (Guid id in ids)
        {
            Result<WorkflowDefinitionDto> one = await GetAsync(id, ct);

            if (one.Succeeded)
            {
                items.Add(one.Value!);
            }
        }

        return Result.Success(new PagedResult<WorkflowDefinitionDto>(
            items, total, paging.Page, paging.PageSize));
    }

    public async Task<Result<WorkflowDefinitionDto>> GetAsync(Guid id, CancellationToken ct = default)
    {
        WorkflowDefinition? workflow = await _db.WorkflowDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == id, ct);

        return workflow is null
            ? Result<WorkflowDefinitionDto>.Failure(NotFound())
            : Result.Success(await BuildAsync(workflow, ct));
    }

    public async Task<Result<WorkflowDefinitionDto?>> GetForFormAsync(
        Guid formId,
        CancellationToken ct = default)
    {
        WorkflowDefinition? workflow = await _db.WorkflowDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.FormId == formId, ct);

        // Null is a perfectly good answer: most forms need no approval, and the
        // builder shows "no workflow yet" rather than an error.
        return workflow is null
            ? Result.Success<WorkflowDefinitionDto?>(null)
            : Result.Success<WorkflowDefinitionDto?>(await BuildAsync(workflow, ct));
    }

    // ------------------------------------------------------------------ write

    public async Task<Result<WorkflowDefinitionDto>> CreateAsync(
        CreateWorkflowRequest request,
        CancellationToken ct = default)
    {
        if (!ConfigurationGuards.TryNormaliseCode(request.Code, out string code, out AppError? codeError))
        {
            return Result<WorkflowDefinitionDto>.Failure(codeError!);
        }

        FormDefinition? form = await _db.FormDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == request.FormId, ct);

        if (form is null)
        {
            return Result<WorkflowDefinitionDto>.Failure(
                new AppError("not_found", "That form was not found.", ErrorKind.NotFound));
        }

        if (await _db.WorkflowDefinitions.AnyAsync(w => w.FormId == request.FormId, ct))
        {
            return Result<WorkflowDefinitionDto>.Failure(new AppError(
                "workflow_exists",
                $"'{form.Name}' already has an approval workflow. Edit that one instead.",
                ErrorKind.Conflict));
        }

        if (await _db.WorkflowDefinitions.AnyAsync(w => w.Code == code, ct))
        {
            return Result<WorkflowDefinitionDto>.Failure(
                ConfigurationGuards.DuplicateCode("workflow", code));
        }

        WorkflowDefinition workflow = new()
        {
            FormId = form.Id,
            Code = code,
            Name = request.Name.Trim(),
            Description = Trim(request.Description),
            Status = FormStatus.Draft,
            IsActive = true
        };

        _db.WorkflowDefinitions.Add(workflow);
        await _db.SaveChangesAsync(ct);

        return Result.Success(await BuildAsync(workflow, ct));
    }

    public async Task<Result<WorkflowDefinitionDto>> UpdateAsync(
        Guid id,
        UpdateWorkflowRequest request,
        CancellationToken ct = default)
    {
        WorkflowDefinition? workflow = await _db.WorkflowDefinitions
            .FirstOrDefaultAsync(w => w.Id == id, ct);

        if (workflow is null)
        {
            return Result<WorkflowDefinitionDto>.Failure(NotFound());
        }

        // Naming stays editable in both states, like a form's: correcting a typo is
        // not a structural change and should not require unpublishing.
        workflow.Name = request.Name.Trim();
        workflow.Description = Trim(request.Description);
        workflow.IsActive = request.IsActive;

        await _db.SaveChangesAsync(ct);

        return Result.Success(await BuildAsync(workflow, ct));
    }

    public async Task<Result<WorkflowDefinitionDto>> SaveStepsAsync(
        Guid id,
        SaveWorkflowStepsRequest request,
        CancellationToken ct = default)
    {
        WorkflowDefinition? workflow = await _db.WorkflowDefinitions
            .FirstOrDefaultAsync(w => w.Id == id, ct);

        if (workflow is null)
        {
            return Result<WorkflowDefinitionDto>.Failure(NotFound());
        }

        if (!FormLifecycleRules.CanEditStructure(workflow.Status))
        {
            return Result<WorkflowDefinitionDto>.Failure(new AppError(
                "not_editable",
                "This workflow is published. Revert it to draft before changing its steps — approvals already in flight keep the route they started under.",
                ErrorKind.Conflict));
        }

        Result<FormDefinitionContractDto> contract =
            await _structures.GetContractAsync(workflow.FormId, ct);

        if (contract.Failed)
        {
            return Result<WorkflowDefinitionDto>.Failure(contract.Error!);
        }

        WorkflowValidator.Outcome outcome = WorkflowValidator.Validate(request, contract.Value!);

        if (!outcome.IsValid)
        {
            return Result<WorkflowDefinitionDto>.Failure(new AppError(
                "invalid_workflow",
                outcome.Errors.Count == 1
                    ? "One step needs attention."
                    : $"{outcome.Errors.Count} steps need attention.",
                ErrorKind.Validation,
                outcome.Errors));
        }

        // Roles and users are checked against the database here rather than in the
        // validator, which is pure. A step pointing at a role that has been deleted
        // is the classic way a route stops being executable.
        Result? reference = await CheckApproverReferencesAsync(request, ct);

        if (reference is not null)
        {
            return Result<WorkflowDefinitionDto>.Failure(reference.Error!);
        }

        var strategy = _db.Database.CreateExecutionStrategy();

        Guid workflowId = workflow.Id;

        await strategy.ExecuteAsync(async () =>
        {
            // A retry re-enters with whatever the failed attempt left tracked;
            // clearing makes the second run identical to the first. Only workflowId
            // is needed past this point.
            _db.ChangeTracker.Clear();

            await using var transaction = await _db.Database.BeginTransactionAsync(ct);

            // Replaced wholesale, like a form's structure: reordering becomes trivial
            // and a partial update cannot leave a route with a gap in it.
            //
            // Phase 9 fix. The Phase 8 version deleted every old step, but approval
            // tasks point at their step with a RESTRICT foreign key — so the first
            // time an admin edited a route that had been used, the save failed. A
            // step approvals point at is now RETIRED instead: kept for the approvals
            // that still read it, gone from the route itself. A step nothing points
            // at is deleted as before.
            List<WorkflowStep> existing = await _db.WorkflowSteps
                .Where(s => s.WorkflowDefinitionId == workflowId && !s.IsRetired)
                .ToListAsync(ct);

            Guid[] existingIds = existing.Select(s => s.Id).ToArray();

            HashSet<Guid> inUse = (await _db.ApprovalTasks
                    .IgnoreQueryFilters()
                    .Where(t => existingIds.Contains(t.WorkflowStepId))
                    .Select(t => t.WorkflowStepId)
                    .Distinct()
                    .ToListAsync(ct))
                .ToHashSet();

            foreach (WorkflowStep step in existing)
            {
                if (inUse.Contains(step.Id))
                {
                    step.IsRetired = true;
                }
                else
                {
                    _db.WorkflowSteps.Remove(step);
                }
            }

            // Saved before the new steps go in, so the live positions are free for
            // them — the unique index covers live steps only.
            await _db.SaveChangesAsync(ct);

            foreach (SaveWorkflowStepRequest step in request.Steps.OrderBy(s => s.Sequence))
            {
                _db.WorkflowSteps.Add(new WorkflowStep
                {
                    WorkflowDefinitionId = workflowId,
                    Sequence = step.Sequence,
                    Name = step.Name.Trim(),
                    Instructions = Trim(step.Instructions),
                    ApproverKind = step.ApproverKind,
                    ApproverRoleId = step.ApproverKind == ApproverKind.Role ? step.ApproverRoleId : null,
                    ApproverUserId = step.ApproverKind == ApproverKind.User ? step.ApproverUserId : null,
                    ApproverFieldName = step.ApproverKind == ApproverKind.FieldUser
                        ? step.ApproverFieldName?.Trim()
                        : null,
                    SlaDays = step.SlaDays,
                    AllowSelfApproval = step.AllowSelfApproval,
                    ConditionJson = step.Condition is null
                        ? null
                        : JsonSerializer.Serialize(step.Condition, Json)
                });
            }

            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        });

        return Result.Success(await BuildAsync(workflow, ct));
    }

    public async Task<Result<WorkflowDefinitionDto>> PublishAsync(Guid id, CancellationToken ct = default)
    {
        WorkflowDefinition? workflow = await _db.WorkflowDefinitions
            .FirstOrDefaultAsync(w => w.Id == id, ct);

        if (workflow is null)
        {
            return Result<WorkflowDefinitionDto>.Failure(NotFound());
        }

        string? failure = FormLifecycleRules
            .DescribeTransitionFailure(workflow.Status, FormStatus.Published);

        if (failure is not null)
        {
            return Result<WorkflowDefinitionDto>.Failure(
                new AppError("invalid_transition", failure, ErrorKind.Conflict));
        }

        int steps = await _db.WorkflowSteps.CountAsync(s => s.WorkflowDefinitionId == id && !s.IsRetired, ct);

        if (steps == 0)
        {
            return Result<WorkflowDefinitionDto>.Failure(new AppError(
                "no_steps",
                "Add at least one step before publishing. A route with no steps would send every submission nowhere.",
                ErrorKind.Validation));
        }

        workflow.Status = FormStatus.Published;
        workflow.PublishedAtUtc = _clock.UtcNow;
        workflow.PublishedBy = _currentUser.UserId;

        await _db.SaveChangesAsync(ct);

        return Result.Success(await BuildAsync(workflow, ct));
    }

    public async Task<Result<WorkflowDefinitionDto>> RevertToDraftAsync(
        Guid id,
        CancellationToken ct = default)
    {
        WorkflowDefinition? workflow = await _db.WorkflowDefinitions
            .FirstOrDefaultAsync(w => w.Id == id, ct);

        if (workflow is null)
        {
            return Result<WorkflowDefinitionDto>.Failure(NotFound());
        }

        string? failure = FormLifecycleRules
            .DescribeTransitionFailure(workflow.Status, FormStatus.Draft);

        if (failure is not null)
        {
            return Result<WorkflowDefinitionDto>.Failure(
                new AppError("invalid_transition", failure, ErrorKind.Conflict));
        }

        workflow.Status = FormStatus.Draft;
        await _db.SaveChangesAsync(ct);

        return Result.Success(await BuildAsync(workflow, ct));
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        WorkflowDefinition? workflow = await _db.WorkflowDefinitions
            .FirstOrDefaultAsync(w => w.Id == id, ct);

        if (workflow is null)
        {
            return Result.Failure(NotFound());
        }

        bool inFlight = await _db.ApprovalTasks.AnyAsync(
            t => t.WorkflowDefinitionId == id
                 && (t.Status == ApprovalTaskStatus.Pending || t.Status == ApprovalTaskStatus.Waiting),
            ct);

        if (inFlight)
        {
            return Result.Failure(new AppError(
                "in_use",
                "Approvals are still in flight on this workflow. Let them finish, or cancel those submissions first.",
                ErrorKind.Conflict));
        }

        workflow.IsDeleted = true;
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    // -------------------------------------------------------- approver lookup

    public async Task<Result<IReadOnlyList<ApproverOptionDto>>> GetRoleOptionsAsync(
        CancellationToken ct = default)
    {
        List<ApproverOptionDto> roles = await _db.Roles
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new ApproverOptionDto
            {
                Id = r.Id,
                Name = r.Name ?? string.Empty,
                Detail = r.Description
            })
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ApproverOptionDto>>(roles);
    }

    public async Task<Result<IReadOnlyList<ApproverOptionDto>>> GetUserOptionsAsync(
        string? search,
        CancellationToken ct = default)
    {
        IQueryable<Identity.ApplicationUser> source = _db.Users
            .AsNoTracking()
            .Where(u => u.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            // Phase 12A — lower-cased and matched with LIKE on lower(column): case-insensitive
            // on every database, where ILIKE was PostgreSQL only.
            string term = $"%{search.Trim().ToLowerInvariant()}%";
            source = source.Where(u => EF.Functions.Like(u.FullName.ToLower(), term)
                                       || EF.Functions.Like(u.UserName!.ToLower(), term));
        }

        List<ApproverOptionDto> users = await source
            .OrderBy(u => u.FullName)
            .Take(50)
            .Select(u => new ApproverOptionDto
            {
                Id = u.Id,
                Name = u.FullName,
                Detail = u.Designation ?? u.Department
            })
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ApproverOptionDto>>(users);
    }

    // --------------------------------------------------------------- building

    private async Task<Result?> CheckApproverReferencesAsync(
        SaveWorkflowStepsRequest request,
        CancellationToken ct)
    {
        Guid[] roleIds = request.Steps
            .Where(s => s.ApproverKind == ApproverKind.Role && s.ApproverRoleId.HasValue)
            .Select(s => s.ApproverRoleId!.Value).Distinct().ToArray();

        Guid[] userIds = request.Steps
            .Where(s => s.ApproverKind == ApproverKind.User && s.ApproverUserId.HasValue)
            .Select(s => s.ApproverUserId!.Value).Distinct().ToArray();

        if (roleIds.Length > 0)
        {
            int found = await _db.Roles.CountAsync(r => roleIds.Contains(r.Id), ct);

            if (found != roleIds.Length)
            {
                return Result.Failure(new AppError(
                    "unknown_role", "A step points at a role that no longer exists.", ErrorKind.Validation));
            }
        }

        if (userIds.Length > 0)
        {
            int found = await _db.Users.CountAsync(u => userIds.Contains(u.Id) && u.IsActive, ct);

            if (found != userIds.Length)
            {
                return Result.Failure(new AppError(
                    "unknown_user",
                    "A step points at a person who no longer exists or is not active.",
                    ErrorKind.Validation));
            }
        }

        return null;
    }

    private async Task<WorkflowDefinitionDto> BuildAsync(
        WorkflowDefinition workflow,
        CancellationToken ct)
    {
        List<WorkflowStep> steps = await _db.WorkflowSteps
            .AsNoTracking()
            .Where(s => s.WorkflowDefinitionId == workflow.Id && !s.IsRetired)
            .OrderBy(s => s.Sequence)
            .ToListAsync(ct);

        var form = await _db.FormDefinitions
            .AsNoTracking()
            .Where(f => f.Id == workflow.FormId)
            .Select(f => new
            {
                f.Code,
                f.Name,
                ModuleName = _db.Modules.Where(m => m.Id == f.ModuleId).Select(m => m.Name).FirstOrDefault()
            })
            .FirstOrDefaultAsync(ct);

        Guid[] roleIds = steps.Where(s => s.ApproverRoleId.HasValue)
            .Select(s => s.ApproverRoleId!.Value).Distinct().ToArray();

        Dictionary<Guid, string> roleNames = await _db.Roles
            .AsNoTracking()
            .Where(r => roleIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Name ?? string.Empty, ct);

        Guid[] userIds = steps.Where(s => s.ApproverUserId.HasValue)
            .Select(s => s.ApproverUserId!.Value).Distinct().ToArray();

        Dictionary<Guid, string> userNames = await _db.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return new WorkflowDefinitionDto
        {
            Id = workflow.Id,
            FormId = workflow.FormId,
            FormCode = form?.Code ?? string.Empty,
            FormName = form?.Name ?? string.Empty,
            ModuleName = form?.ModuleName ?? string.Empty,
            Code = workflow.Code,
            Name = workflow.Name,
            Description = workflow.Description,
            Status = workflow.Status,
            IsActive = workflow.IsActive,
            PublishedAtUtc = workflow.PublishedAtUtc,
            CreatedAtUtc = workflow.CreatedAtUtc,
            ModifiedAtUtc = workflow.ModifiedAtUtc,

            // Computed server-side from the same lifecycle rules a form uses.
            CanEditSteps = FormLifecycleRules.CanEditStructure(workflow.Status),
            CanPublish = FormLifecycleRules.CanTransition(workflow.Status, FormStatus.Published),
            CanRevertToDraft = FormLifecycleRules.CanTransition(workflow.Status, FormStatus.Draft),

            Steps = steps.Select(step => new WorkflowStepDto
            {
                Id = step.Id,
                Sequence = step.Sequence,
                Name = step.Name,
                Instructions = step.Instructions,
                ApproverKind = step.ApproverKind,
                ApproverRoleId = step.ApproverRoleId,
                ApproverRoleName = step.ApproverRoleId is Guid role
                    ? roleNames.GetValueOrDefault(role, "Unknown role")
                    : null,
                ApproverUserId = step.ApproverUserId,
                ApproverUserName = step.ApproverUserId is Guid user
                    ? userNames.GetValueOrDefault(user, "Unknown")
                    : null,
                ApproverFieldName = step.ApproverFieldName,
                SlaDays = step.SlaDays,
                AllowSelfApproval = step.AllowSelfApproval,
                Condition = string.IsNullOrWhiteSpace(step.ConditionJson)
                    ? null
                    : JsonSerializer.Deserialize<ConditionGroupDto>(step.ConditionJson, Json)
            }).ToList()
        };
    }

    private static AppError NotFound()
        => new("not_found", "That workflow was not found.", ErrorKind.NotFound);

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
