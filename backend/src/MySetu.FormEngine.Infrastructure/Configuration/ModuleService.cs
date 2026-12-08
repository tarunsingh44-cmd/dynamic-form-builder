using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Configuration;

/// <summary>
/// The only module service there will ever be. Adding "Vehicle Inspection" is a row
/// created through CreateAsync, not a new class.
/// </summary>
public sealed class ModuleService : IModuleService
{
    private const string EntityName = "module";

    private static readonly HashSet<string> SortableColumns =
        new(StringComparer.OrdinalIgnoreCase) { "code", "name", "displayOrder", "createdAtUtc" };

    private readonly AppDbContext _db;

    public ModuleService(AppDbContext db) => _db = db;

    public async Task<Result<PagedResult<ModuleDto>>> SearchAsync(
        PagedRequest request,
        bool? isActive,
        CancellationToken ct = default)
    {
        IQueryable<Module> query = _db.Modules.AsNoTracking();

        if (isActive is not null)
        {
            query = query.Where(m => m.IsActive == isActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            // Phase 12A — lower-cased and matched with LIKE on lower(column): case-insensitive
            // on every database, where ILIKE was PostgreSQL only.
            string term = $"%{request.Search.Trim().ToLowerInvariant()}%";
            query = query.Where(m =>
                EF.Functions.Like(m.Code.ToLower(), term) ||
                EF.Functions.Like(m.Name.ToLower(), term) ||
                (m.Description != null && EF.Functions.Like(m.Description.ToLower(), term)));
        }

        string sortBy = request.SortBy is not null && SortableColumns.Contains(request.SortBy)
            ? request.SortBy
            : "displayOrder";

        query = (sortBy.ToLowerInvariant(), request.SortDescending) switch
        {
            ("code", false) => query.OrderBy(m => m.Code),
            ("code", true) => query.OrderByDescending(m => m.Code),
            ("name", false) => query.OrderBy(m => m.Name),
            ("name", true) => query.OrderByDescending(m => m.Name),
            ("createdatutc", false) => query.OrderBy(m => m.CreatedAtUtc),
            ("createdatutc", true) => query.OrderByDescending(m => m.CreatedAtUtc),
            (_, true) => query.OrderByDescending(m => m.DisplayOrder).ThenByDescending(m => m.Name),
            _ => query.OrderBy(m => m.DisplayOrder).ThenBy(m => m.Name)
        };

        int total = await query.CountAsync(ct);

        List<ModuleDto> items = await query
            .Skip(request.Skip)
            .Take(request.PageSize)
            .Select(Projection)
            .ToListAsync(ct);

        return Result.Success(new PagedResult<ModuleDto>(items, total, request.Page, request.PageSize));
    }

    public async Task<Result<ModuleDto>> GetAsync(Guid id, CancellationToken ct = default)
    {
        ModuleDto? module = await _db.Modules
            .AsNoTracking()
            .Where(m => m.Id == id)
            .Select(Projection)
            .FirstOrDefaultAsync(ct);

        return module is null
            ? Result<ModuleDto>.Failure(ConfigurationGuards.NotFound(EntityName))
            : Result.Success(module);
    }

    public async Task<Result<ModuleDto>> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        string normalised = CodeRules.Normalise(code);

        ModuleDto? module = await _db.Modules
            .AsNoTracking()
            .Where(m => m.Code == normalised)
            .Select(Projection)
            .FirstOrDefaultAsync(ct);

        return module is null
            ? Result<ModuleDto>.Failure(ConfigurationGuards.NotFound(EntityName))
            : Result.Success(module);
    }

    public async Task<Result<ModuleDto>> CreateAsync(CreateModuleRequest request, CancellationToken ct = default)
    {
        if (!ConfigurationGuards.TryNormaliseCode(request.Code, out string code, out AppError? codeError))
        {
            return Result<ModuleDto>.Failure(codeError!);
        }

        if (await _db.Modules.AnyAsync(m => m.Code == code, ct))
        {
            return Result<ModuleDto>.Failure(ConfigurationGuards.DuplicateCode(EntityName, code));
        }

        Module module = new()
        {
            Code = code,
            Name = request.Name.Trim(),
            Description = Trim(request.Description),
            Icon = Trim(request.Icon),
            DisplayOrder = request.DisplayOrder,
            IsActive = request.IsActive,
            ShowFormsAsTabs = request.ShowFormsAsTabs
        };

        _db.Modules.Add(module);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(module.Id, ct);
    }

    public async Task<Result<ModuleDto>> UpdateAsync(
        Guid id,
        UpdateModuleRequest request,
        CancellationToken ct = default)
    {
        Module? module = await _db.Modules.FirstOrDefaultAsync(m => m.Id == id, ct);

        if (module is null)
        {
            return Result<ModuleDto>.Failure(ConfigurationGuards.NotFound(EntityName));
        }

        // Code is intentionally not updatable: it is referenced by URLs and by
        // exported configuration, so it is assigned once and left alone.
        module.Name = request.Name.Trim();
        module.Description = Trim(request.Description);
        module.Icon = Trim(request.Icon);
        module.DisplayOrder = request.DisplayOrder;
        module.IsActive = request.IsActive;
        module.ShowFormsAsTabs = request.ShowFormsAsTabs;

        await _db.SaveChangesAsync(ct);

        return await GetAsync(module.Id, ct);
    }

    public async Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        Module? module = await _db.Modules.FirstOrDefaultAsync(m => m.Id == id, ct);

        if (module is null)
        {
            return Result.Failure(ConfigurationGuards.NotFound(EntityName));
        }

        module.IsActive = isActive;
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        Module? module = await _db.Modules.FirstOrDefaultAsync(m => m.Id == id, ct);

        if (module is null)
        {
            return Result.Failure(ConfigurationGuards.NotFound(EntityName));
        }

        // A module that still holds forms is not deleted: the forms would be
        // orphaned, and submissions in later phases point at those forms.
        // Deactivating is the way to retire a module that has content.
        bool hasForms = await _db.FormDefinitions.AnyAsync(f => f.ModuleId == id, ct);

        if (hasForms)
        {
            return Result.Failure(ConfigurationGuards.InUse(
                "This module still contains forms. Move or delete them first, or deactivate the module instead."));
        }

        // Soft delete: the auditing interceptor turns this into a flag update.
        _db.Modules.Remove(module);
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<Result> ReorderAsync(IReadOnlyList<Guid> orderedIds, CancellationToken ct = default)
    {
        List<Module> modules = await _db.Modules
            .Where(m => orderedIds.Contains(m.Id))
            .ToListAsync(ct);

        if (modules.Count != orderedIds.Count)
        {
            return Result.Failure(
                "unknown_module",
                "One or more modules in the new order no longer exist.",
                ErrorKind.Validation);
        }

        for (int index = 0; index < orderedIds.Count; index++)
        {
            Module? module = modules.FirstOrDefault(m => m.Id == orderedIds[index]);

            if (module is not null)
            {
                module.DisplayOrder = index;
            }
        }

        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<ModuleNavigationDto>>> GetNavigationAsync(CancellationToken ct = default)
    {
        List<ModuleNavigationDto> modules = await _db.Modules
            .AsNoTracking()
            .Where(m => m.IsActive)
            .OrderBy(m => m.DisplayOrder)
            .ThenBy(m => m.Name)
            .Select(m => new ModuleNavigationDto
            {
                Id = m.Id,
                Code = m.Code,
                Name = m.Name,
                Icon = m.Icon,
                RouteSegment = m.Code.ToLower().Replace("_", "-"),
                DisplayOrder = m.DisplayOrder,
                ShowFormsAsTabs = m.ShowFormsAsTabs,

                // Only forms an end user could actually open.
                Forms = m.Forms
                    .Where(f => f.IsActive && f.Status == FormStatus.Published)
                    .OrderBy(f => f.DisplayOrder)
                    .ThenBy(f => f.Name)
                    .Select(f => new FormNavigationDto
                    {
                        Id = f.Id,
                        Code = f.Code,
                        Name = f.Name,
                        Description = f.Description,
                        DisplayOrder = f.DisplayOrder
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ModuleNavigationDto>>(modules);
    }

    /// <summary>
    /// Projection shared by every read path.
    ///
    /// It is an Expression field, not a method: EF Core cannot translate a call to a
    /// C# method inside Select, so a method here would either throw at runtime or
    /// silently pull whole entities into memory first.
    /// </summary>
    private static readonly Expression<Func<Module, ModuleDto>> Projection = m => new ModuleDto
    {
        Id = m.Id,
        Code = m.Code,
        Name = m.Name,
        Description = m.Description,
        Icon = m.Icon,
        DisplayOrder = m.DisplayOrder,
        IsActive = m.IsActive,
        ShowFormsAsTabs = m.ShowFormsAsTabs,
        RouteSegment = m.Code.ToLower().Replace("_", "-"),
        FormCount = m.Forms.Count,
        PublishedFormCount = m.Forms.Count(f => f.Status == FormStatus.Published),
        CreatedAtUtc = m.CreatedAtUtc,
        ModifiedAtUtc = m.ModifiedAtUtc
    };

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
