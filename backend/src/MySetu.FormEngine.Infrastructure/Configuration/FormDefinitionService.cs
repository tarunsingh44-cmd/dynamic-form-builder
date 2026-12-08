using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Configuration;

/// <summary>
/// Form definitions and their Draft/Published lifecycle.
///
/// Phase 2 owns the row and the state machine. Phase 3 adds the structure that hangs
/// off it — and the guard that structure may only change while the form is a draft
/// already lives here, in <see cref="FormLifecycleRules"/>.
/// </summary>
public sealed class FormDefinitionService : IFormDefinitionService
{
    private const string EntityName = "form";

    private static readonly HashSet<string> SortableColumns =
        new(StringComparer.OrdinalIgnoreCase) { "code", "name", "status", "displayOrder", "createdAtUtc", "moduleName" };

    private static readonly Expression<Func<FormDefinition, FormDefinitionDto>> Projection = f => new FormDefinitionDto
    {
        Id = f.Id,
        ModuleId = f.ModuleId,
        ModuleCode = f.Module!.Code,
        ModuleName = f.Module!.Name,
        Code = f.Code,
        Name = f.Name,
        Description = f.Description,
        Instructions = f.Instructions,
        Status = f.Status,
        IsActive = f.IsActive,
        DisplayOrder = f.DisplayOrder,
        PublishedAtUtc = f.PublishedAtUtc,
        CreatedAtUtc = f.CreatedAtUtc,
        ModifiedAtUtc = f.ModifiedAtUtc
    };

    private readonly AppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public FormDefinitionService(AppDbContext db, ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<PagedResult<FormDefinitionDto>>> SearchAsync(
        PagedRequest request,
        FormQuery query,
        CancellationToken ct = default)
    {
        IQueryable<FormDefinition> forms = _db.FormDefinitions.AsNoTracking();

        if (query.ModuleId is not null)
        {
            forms = forms.Where(f => f.ModuleId == query.ModuleId.Value);
        }

        if (query.Status is not null)
        {
            forms = forms.Where(f => f.Status == query.Status.Value);
        }

        if (query.IsActive is not null)
        {
            forms = forms.Where(f => f.IsActive == query.IsActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            // Phase 12A — lower-cased and matched with LIKE on lower(column): case-insensitive
            // on every database, where ILIKE was PostgreSQL only.
            string term = $"%{request.Search.Trim().ToLowerInvariant()}%";
            forms = forms.Where(f =>
                EF.Functions.Like(f.Code.ToLower(), term) ||
                EF.Functions.Like(f.Name.ToLower(), term) ||
                (f.Description != null && EF.Functions.Like(f.Description.ToLower(), term)));
        }

        string sortBy = request.SortBy is not null && SortableColumns.Contains(request.SortBy)
            ? request.SortBy
            : "displayOrder";

        forms = (sortBy.ToLowerInvariant(), request.SortDescending) switch
        {
            ("code", false) => forms.OrderBy(f => f.Code),
            ("code", true) => forms.OrderByDescending(f => f.Code),
            ("name", false) => forms.OrderBy(f => f.Name),
            ("name", true) => forms.OrderByDescending(f => f.Name),
            ("status", false) => forms.OrderBy(f => f.Status).ThenBy(f => f.Name),
            ("status", true) => forms.OrderByDescending(f => f.Status).ThenBy(f => f.Name),
            ("modulename", false) => forms.OrderBy(f => f.Module!.Name).ThenBy(f => f.DisplayOrder),
            ("modulename", true) => forms.OrderByDescending(f => f.Module!.Name).ThenBy(f => f.DisplayOrder),
            ("createdatutc", false) => forms.OrderBy(f => f.CreatedAtUtc),
            ("createdatutc", true) => forms.OrderByDescending(f => f.CreatedAtUtc),
            (_, true) => forms.OrderByDescending(f => f.DisplayOrder).ThenByDescending(f => f.Name),
            _ => forms.OrderBy(f => f.DisplayOrder).ThenBy(f => f.Name)
        };

        int total = await forms.CountAsync(ct);

        List<FormDefinitionDto> items = await forms
            .Skip(request.Skip)
            .Take(request.PageSize)
            .Select(Projection)
            .ToListAsync(ct);

        foreach (FormDefinitionDto item in items)
        {
            Decorate(item);
        }

        return Result.Success(new PagedResult<FormDefinitionDto>(items, total, request.Page, request.PageSize));
    }

    public async Task<Result<FormDefinitionDto>> GetAsync(Guid id, CancellationToken ct = default)
    {
        FormDefinitionDto? form = await _db.FormDefinitions
            .AsNoTracking()
            .Where(f => f.Id == id)
            .Select(Projection)
            .FirstOrDefaultAsync(ct);

        if (form is null)
        {
            return Result<FormDefinitionDto>.Failure(ConfigurationGuards.NotFound(EntityName));
        }

        Decorate(form);
        return Result.Success(form);
    }

    public async Task<Result<FormDefinitionDto>> CreateAsync(CreateFormRequest request, CancellationToken ct = default)
    {
        if (!ConfigurationGuards.TryNormaliseCode(request.Code, out string code, out AppError? codeError))
        {
            return Result<FormDefinitionDto>.Failure(codeError!);
        }

        if (!await _db.Modules.AnyAsync(m => m.Id == request.ModuleId, ct))
        {
            return Result<FormDefinitionDto>.Failure(new AppError(
                "unknown_module",
                "That module does not exist.",
                ErrorKind.Validation,
                new Dictionary<string, string[]> { ["moduleId"] = ["Select an existing module."] }));
        }

        // Codes are unique per module, not globally: two modules may each have a
        // form coded MONTHLY without colliding.
        if (await _db.FormDefinitions.AnyAsync(f => f.ModuleId == request.ModuleId && f.Code == code, ct))
        {
            return Result<FormDefinitionDto>.Failure(ConfigurationGuards.DuplicateCode(EntityName, code));
        }

        FormDefinition form = new()
        {
            ModuleId = request.ModuleId,
            Code = code,
            Name = request.Name.Trim(),
            Description = Trim(request.Description),
            Instructions = Trim(request.Instructions),
            DisplayOrder = request.DisplayOrder,

            // Always born a draft. There is no way to create something published.
            Status = FormStatus.Draft,
            IsActive = true
        };

        _db.FormDefinitions.Add(form);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(form.Id, ct);
    }

    public async Task<Result<FormDefinitionDto>> UpdateAsync(
        Guid id,
        UpdateFormRequest request,
        CancellationToken ct = default)
    {
        FormDefinition? form = await _db.FormDefinitions.FirstOrDefaultAsync(f => f.Id == id, ct);

        if (form is null)
        {
            return Result<FormDefinitionDto>.Failure(ConfigurationGuards.NotFound(EntityName));
        }

        // Re-homing a form is a structural move, so it is a draft-only operation.
        if (form.ModuleId != request.ModuleId)
        {
            if (!FormLifecycleRules.CanEditStructure(form.Status))
            {
                return Result<FormDefinitionDto>.Failure(
                    "form_published",
                    "A published form cannot be moved to another module. Revert it to draft first.",
                    ErrorKind.Conflict);
            }

            if (!await _db.Modules.AnyAsync(m => m.Id == request.ModuleId, ct))
            {
                return Result<FormDefinitionDto>.Failure(new AppError(
                    "unknown_module",
                    "That module does not exist.",
                    ErrorKind.Validation,
                    new Dictionary<string, string[]> { ["moduleId"] = ["Select an existing module."] }));
            }

            if (await _db.FormDefinitions.AnyAsync(
                    f => f.ModuleId == request.ModuleId && f.Code == form.Code && f.Id != form.Id, ct))
            {
                return Result<FormDefinitionDto>.Failure(
                    ConfigurationGuards.DuplicateCode(EntityName, form.Code));
            }

            form.ModuleId = request.ModuleId;
        }

        // Names, descriptions and instructions stay editable in both states: fixing a
        // typo should not require unpublishing a live form.
        form.Name = request.Name.Trim();
        form.Description = Trim(request.Description);
        form.Instructions = Trim(request.Instructions);
        form.DisplayOrder = request.DisplayOrder;
        form.IsActive = request.IsActive;

        await _db.SaveChangesAsync(ct);

        return await GetAsync(form.Id, ct);
    }

    public Task<Result<FormDefinitionDto>> PublishAsync(Guid id, CancellationToken ct = default)
        => TransitionAsync(id, FormStatus.Published, ct);

    public Task<Result<FormDefinitionDto>> RevertToDraftAsync(Guid id, CancellationToken ct = default)
        => TransitionAsync(id, FormStatus.Draft, ct);

    private async Task<Result<FormDefinitionDto>> TransitionAsync(
        Guid id,
        FormStatus target,
        CancellationToken ct)
    {
        FormDefinition? form = await _db.FormDefinitions.FirstOrDefaultAsync(f => f.Id == id, ct);

        if (form is null)
        {
            return Result<FormDefinitionDto>.Failure(ConfigurationGuards.NotFound(EntityName));
        }

        // The rules live in Domain so the API, the service and the Phase 4 builder
        // toolbar all get the same answer.
        string? failure = FormLifecycleRules.DescribeTransitionFailure(form.Status, target);

        if (failure is not null)
        {
            return Result<FormDefinitionDto>.Failure("invalid_transition", failure, ErrorKind.Conflict);
        }

        form.Status = target;

        if (target == FormStatus.Published)
        {
            form.PublishedAtUtc = _clock.UtcNow;
            form.PublishedBy = _currentUser.UserId;
        }
        else
        {
            // Reverting clears the stamp: the next publish is a new event.
            form.PublishedAtUtc = null;
            form.PublishedBy = null;
        }

        await _db.SaveChangesAsync(ct);

        return await GetAsync(form.Id, ct);
    }

    public async Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        FormDefinition? form = await _db.FormDefinitions.FirstOrDefaultAsync(f => f.Id == id, ct);

        if (form is null)
        {
            return Result.Failure(ConfigurationGuards.NotFound(EntityName));
        }

        form.IsActive = isActive;
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        FormDefinition? form = await _db.FormDefinitions.FirstOrDefaultAsync(f => f.Id == id, ct);

        if (form is null)
        {
            return Result.Failure(ConfigurationGuards.NotFound(EntityName));
        }

        // Published forms are the ones end users can reach, so deleting one is
        // treated as a mistake rather than a shortcut.
        if (form.Status == FormStatus.Published)
        {
            return Result.Failure(ConfigurationGuards.InUse(
                "Revert the form to draft before deleting it, or deactivate it instead."));
        }

        _db.FormDefinitions.Remove(form);
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    /// <summary>
    /// Fills the computed capability flags. Done after materialisation because these
    /// are C# rules, not SQL — and the client should never re-derive them.
    /// </summary>
    private static void Decorate(FormDefinitionDto dto)
    {
        dto.CanEditStructure = FormLifecycleRules.CanEditStructure(dto.Status);
        dto.CanPublish = FormLifecycleRules.CanTransition(dto.Status, FormStatus.Published);
        dto.CanRevertToDraft = FormLifecycleRules.CanTransition(dto.Status, FormStatus.Draft);
        dto.CanAcceptSubmissions = FormLifecycleRules.CanAcceptSubmissions(dto.Status, dto.IsActive);
    }

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
