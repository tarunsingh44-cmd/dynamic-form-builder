using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Configuration;

/// <summary>
/// Master lists and their values. One service for Department, Incident Type,
/// Training Type and every list an admin invents later.
/// </summary>
public sealed class MasterDataService : IMasterDataService
{
    private const string MasterName = "master list";
    private const string ItemName = "value";

    private static readonly HashSet<string> MasterSortColumns =
        new(StringComparer.OrdinalIgnoreCase) { "code", "name", "createdAtUtc" };

    private static readonly HashSet<string> ItemSortColumns =
        new(StringComparer.OrdinalIgnoreCase) { "code", "label", "displayOrder" };

    private static readonly Expression<Func<Master, MasterDto>> MasterProjection = m => new MasterDto
    {
        Id = m.Id,
        Code = m.Code,
        Name = m.Name,
        Description = m.Description,
        IsActive = m.IsActive,
        ItemCount = m.Items.Count,
        ActiveItemCount = m.Items.Count(i => i.IsActive),
        ParentMasterId = m.ParentMasterId,
        CreatedAtUtc = m.CreatedAtUtc,
        ModifiedAtUtc = m.ModifiedAtUtc
    };

    private static readonly Expression<Func<MasterItem, MasterItemDto>> ItemProjection = i => new MasterItemDto
    {
        Id = i.Id,
        MasterId = i.MasterId,
        Code = i.Code,
        Label = i.Label,
        DisplayOrder = i.DisplayOrder,
        IsActive = i.IsActive,
        ParentItemId = i.ParentItemId
    };

    private readonly AppDbContext _db;

    public MasterDataService(AppDbContext db) => _db = db;

    // ---------------------------------------------------------------- masters

    public async Task<Result<PagedResult<MasterDto>>> SearchAsync(
        PagedRequest request,
        bool? isActive,
        CancellationToken ct = default)
    {
        IQueryable<Master> query = _db.Masters.AsNoTracking();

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

        string sortBy = request.SortBy is not null && MasterSortColumns.Contains(request.SortBy)
            ? request.SortBy
            : "name";

        query = (sortBy.ToLowerInvariant(), request.SortDescending) switch
        {
            ("code", false) => query.OrderBy(m => m.Code),
            ("code", true) => query.OrderByDescending(m => m.Code),
            ("createdatutc", false) => query.OrderBy(m => m.CreatedAtUtc),
            ("createdatutc", true) => query.OrderByDescending(m => m.CreatedAtUtc),
            (_, true) => query.OrderByDescending(m => m.Name),
            _ => query.OrderBy(m => m.Name)
        };

        int total = await query.CountAsync(ct);

        List<MasterDto> items = await query
            .Skip(request.Skip)
            .Take(request.PageSize)
            .Select(MasterProjection)
            .ToListAsync(ct);

        await FillParentMastersAsync(items, ct);

        return Result.Success(new PagedResult<MasterDto>(items, total, request.Page, request.PageSize));
    }

    public async Task<Result<MasterDto>> GetAsync(Guid id, CancellationToken ct = default)
    {
        MasterDto? master = await _db.Masters
            .AsNoTracking()
            .Where(m => m.Id == id)
            .Select(MasterProjection)
            .FirstOrDefaultAsync(ct);

        if (master is null)
        {
            return Result<MasterDto>.Failure(ConfigurationGuards.NotFound(MasterName));
        }

        await FillParentMastersAsync([master], ct);

        return Result.Success(master);
    }

    public async Task<Result<MasterDto>> CreateAsync(CreateMasterRequest request, CancellationToken ct = default)
    {
        if (!ConfigurationGuards.TryNormaliseCode(request.Code, out string code, out AppError? codeError))
        {
            return Result<MasterDto>.Failure(codeError!);
        }

        if (await _db.Masters.AnyAsync(m => m.Code == code, ct))
        {
            return Result<MasterDto>.Failure(ConfigurationGuards.DuplicateCode(MasterName, code));
        }

        if (request.ParentMasterId is Guid parentId && !await _db.Masters.AnyAsync(m => m.Id == parentId, ct))
        {
            return Result<MasterDto>.Failure(ParentMasterError("That parent list was not found."));
        }

        Master master = new()
        {
            Code = code,
            Name = request.Name.Trim(),
            Description = Trim(request.Description),
            IsActive = request.IsActive,
            ParentMasterId = request.ParentMasterId
        };

        _db.Masters.Add(master);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(master.Id, ct);
    }

    public async Task<Result<MasterDto>> UpdateAsync(
        Guid id,
        UpdateMasterRequest request,
        CancellationToken ct = default)
    {
        Master? master = await _db.Masters.FirstOrDefaultAsync(m => m.Id == id, ct);

        if (master is null)
        {
            return Result<MasterDto>.Failure(ConfigurationGuards.NotFound(MasterName));
        }

        if (master.ParentMasterId != request.ParentMasterId)
        {
            AppError? parentError = await CheckParentMasterChangeAsync(master.Id, request.ParentMasterId, ct);

            if (parentError is not null)
            {
                return Result<MasterDto>.Failure(parentError);
            }

            master.ParentMasterId = request.ParentMasterId;
        }

        master.Name = request.Name.Trim();
        master.Description = Trim(request.Description);
        master.IsActive = request.IsActive;

        await _db.SaveChangesAsync(ct);

        return await GetAsync(master.Id, ct);
    }

    public async Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        Master? master = await _db.Masters.FirstOrDefaultAsync(m => m.Id == id, ct);

        if (master is null)
        {
            return Result.Failure(ConfigurationGuards.NotFound(MasterName));
        }

        master.IsActive = isActive;
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        Master? master = await _db.Masters.FirstOrDefaultAsync(m => m.Id == id, ct);

        if (master is null)
        {
            return Result.Failure(ConfigurationGuards.NotFound(MasterName));
        }

        // Phase 10 — a list other lists hang off cannot go: their values would name
        // parents that no longer exist.
        List<string> children = await _db.Masters
            .AsNoTracking()
            .Where(m => m.ParentMasterId == id)
            .Select(m => m.Name)
            .ToListAsync(ct);

        if (children.Count > 0)
        {
            return Result.Failure(ConfigurationGuards.InUse(
                $"'{master.Name}' is the parent list of {string.Join(", ", children)}. Change or delete those first."));
        }

        // From Phase 3 a dropdown field points at a master by code. Once that exists
        // this check also looks for referencing fields; for now the cascade to items
        // is the only consequence, and it is intended.
        _db.Masters.Remove(master);
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    // ------------------------------------------------------------------ items

    public async Task<Result<PagedResult<MasterItemDto>>> SearchItemsAsync(
        Guid masterId,
        PagedRequest request,
        CancellationToken ct = default)
    {
        if (!await _db.Masters.AnyAsync(m => m.Id == masterId, ct))
        {
            return Result<PagedResult<MasterItemDto>>.Failure(ConfigurationGuards.NotFound(MasterName));
        }

        IQueryable<MasterItem> query = _db.MasterItems
            .AsNoTracking()
            .Where(i => i.MasterId == masterId);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            // Phase 12A — lower-cased and matched with LIKE on lower(column): case-insensitive
            // on every database, where ILIKE was PostgreSQL only.
            string term = $"%{request.Search.Trim().ToLowerInvariant()}%";
            query = query.Where(i =>
                EF.Functions.Like(i.Code.ToLower(), term) ||
                EF.Functions.Like(i.Label.ToLower(), term));
        }

        string sortBy = request.SortBy is not null && ItemSortColumns.Contains(request.SortBy)
            ? request.SortBy
            : "displayOrder";

        query = (sortBy.ToLowerInvariant(), request.SortDescending) switch
        {
            ("code", false) => query.OrderBy(i => i.Code),
            ("code", true) => query.OrderByDescending(i => i.Code),
            ("label", false) => query.OrderBy(i => i.Label),
            ("label", true) => query.OrderByDescending(i => i.Label),
            (_, true) => query.OrderByDescending(i => i.DisplayOrder).ThenByDescending(i => i.Label),
            _ => query.OrderBy(i => i.DisplayOrder).ThenBy(i => i.Label)
        };

        int total = await query.CountAsync(ct);

        List<MasterItemDto> items = await query
            .Skip(request.Skip)
            .Take(request.PageSize)
            .Select(ItemProjection)
            .ToListAsync(ct);

        await FillParentItemsAsync(items, ct);

        return Result.Success(new PagedResult<MasterItemDto>(items, total, request.Page, request.PageSize));
    }

    public async Task<Result<MasterItemDto>> CreateItemAsync(
        Guid masterId,
        CreateMasterItemRequest request,
        CancellationToken ct = default)
    {
        var owner = await _db.Masters
            .AsNoTracking()
            .Where(m => m.Id == masterId)
            .Select(m => new { m.ParentMasterId })
            .FirstOrDefaultAsync(ct);

        if (owner is null)
        {
            return Result<MasterItemDto>.Failure(ConfigurationGuards.NotFound(MasterName));
        }

        if (!ConfigurationGuards.TryNormaliseCode(request.Code, out string code, out AppError? codeError))
        {
            return Result<MasterItemDto>.Failure(codeError!);
        }

        AppError? parentItemError = await CheckParentItemAsync(owner.ParentMasterId ?? Guid.Empty, request.ParentItemId, ct);

        if (parentItemError is not null)
        {
            return Result<MasterItemDto>.Failure(parentItemError);
        }

        if (await _db.MasterItems.AnyAsync(i => i.MasterId == masterId && i.Code == code, ct))
        {
            return Result<MasterItemDto>.Failure(ConfigurationGuards.DuplicateCode(ItemName, code));
        }

        MasterItem item = new()
        {
            MasterId = masterId,
            Code = code,
            Label = request.Label.Trim(),
            DisplayOrder = request.DisplayOrder,
            IsActive = request.IsActive,
            ParentItemId = request.ParentItemId
        };

        _db.MasterItems.Add(item);
        await _db.SaveChangesAsync(ct);

        return Result.Success(await ItemDtoAsync(item, ct));
    }

    public async Task<Result<MasterItemDto>> UpdateItemAsync(
        Guid masterId,
        Guid itemId,
        UpdateMasterItemRequest request,
        CancellationToken ct = default)
    {
        MasterItem? item = await _db.MasterItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.MasterId == masterId, ct);

        if (item is null)
        {
            return Result<MasterItemDto>.Failure(ConfigurationGuards.NotFound(ItemName));
        }

        Guid parentMasterId = await _db.Masters
            .AsNoTracking()
            .Where(m => m.Id == masterId)
            .Select(m => m.ParentMasterId)
            .FirstOrDefaultAsync(ct) ?? Guid.Empty;

        AppError? parentItemError = await CheckParentItemAsync(parentMasterId, request.ParentItemId, ct);

        if (parentItemError is not null)
        {
            return Result<MasterItemDto>.Failure(parentItemError);
        }

        // Code is not editable. Submissions store the code, so changing it would
        // silently orphan historical answers; the label is what gets corrected.
        item.Label = request.Label.Trim();
        item.DisplayOrder = request.DisplayOrder;
        item.IsActive = request.IsActive;
        item.ParentItemId = request.ParentItemId;

        await _db.SaveChangesAsync(ct);

        return Result.Success(await ItemDtoAsync(item, ct));
    }

    public async Task<Result> SetItemActiveAsync(
        Guid masterId,
        Guid itemId,
        bool isActive,
        CancellationToken ct = default)
    {
        MasterItem? item = await _db.MasterItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.MasterId == masterId, ct);

        if (item is null)
        {
            return Result.Failure(ConfigurationGuards.NotFound(ItemName));
        }

        item.IsActive = isActive;
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<Result> DeleteItemAsync(Guid masterId, Guid itemId, CancellationToken ct = default)
    {
        MasterItem? item = await _db.MasterItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.MasterId == masterId, ct);

        if (item is null)
        {
            return Result.Failure(ConfigurationGuards.NotFound(ItemName));
        }

        // Phase 10 — an Area with Sub-areas under it cannot go.
        int children = await _db.MasterItems.AsNoTracking().CountAsync(i => i.ParentItemId == itemId, ct);

        if (children > 0)
        {
            return Result.Failure(ConfigurationGuards.InUse(
                $"'{item.Label}' has {children} value(s) in another list under it. Move or delete those first, or hide this value instead."));
        }

        _db.MasterItems.Remove(item);
        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<LookupOptionDto>>> GetLookupAsync(
        string masterCode,
        CancellationToken ct = default)
    {
        string code = CodeRules.Normalise(masterCode);

        Master? master = await _db.Masters
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Code == code, ct);

        if (master is null)
        {
            return Result<IReadOnlyList<LookupOptionDto>>.Failure(ConfigurationGuards.NotFound(MasterName));
        }

        // An inactive master yields no options rather than an error: a form that
        // references a retired list should render with an empty dropdown, not break.
        if (!master.IsActive)
        {
            return Result.Success<IReadOnlyList<LookupOptionDto>>([]);
        }

        List<LookupOptionDto> options = await _db.MasterItems
            .AsNoTracking()
            .Where(i => i.MasterId == master.Id && i.IsActive)
            .OrderBy(i => i.DisplayOrder)
            .ThenBy(i => i.Label)
            .Select(i => new LookupOptionDto
            {
                Value = i.Code,
                Label = i.Label,
                ParentValue = i.ParentItemId == null
                    ? null
                    : _db.MasterItems.Where(p => p.Id == i.ParentItemId).Select(p => p.Code).FirstOrDefault()
            })
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<LookupOptionDto>>(options);
    }

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ------------------------------------------------------ Phase 10: parents

    private static AppError ParentMasterError(string message) => new(
        "invalid_parent",
        message,
        ErrorKind.Validation,
        new Dictionary<string, string[]> { ["parentMasterId"] = [message] });

    private static AppError ParentItemError(string message) => new(
        "invalid_parent",
        message,
        ErrorKind.Validation,
        new Dictionary<string, string[]> { ["parentItemId"] = [message] });

    /// <summary>
    /// A new parent list must exist, must not be the list itself, and must not make
    /// a loop (Area under Sub-area under Area). And it cannot change once values of
    /// this list already name parents: they would all point into the wrong list.
    /// </summary>
    private async Task<AppError?> CheckParentMasterChangeAsync(Guid masterId, Guid? newParentId, CancellationToken ct)
    {
        if (await _db.MasterItems.AnyAsync(i => i.MasterId == masterId && i.ParentItemId != null, ct))
        {
            return ParentMasterError(
                "Values in this list already belong to values of its parent list. Clear those first, then change the parent list.");
        }

        if (newParentId is not Guid parentId)
        {
            return null;
        }

        if (parentId == masterId)
        {
            return ParentMasterError("A list cannot be its own parent.");
        }

        Guid? cursor = parentId;

        // Walk up from the proposed parent. Reaching this list again is a loop.
        // Bounded, in case the data already holds one.
        for (int hops = 0; cursor is Guid next && hops < 20; hops++)
        {
            if (next == masterId)
            {
                return ParentMasterError("That would make a loop: the chosen list already hangs off this one.");
            }

            var step = await _db.Masters
                .AsNoTracking()
                .Where(m => m.Id == next)
                .Select(m => new { m.ParentMasterId })
                .FirstOrDefaultAsync(ct);

            if (step is null)
            {
                return hops == 0 ? ParentMasterError("That parent list was not found.") : null;
            }

            cursor = step.ParentMasterId;
        }

        return null;
    }

    /// <summary>
    /// In a list that hangs off another, every value names its parent value, and that
    /// value must come from the parent list. In a list with no parent, none does.
    /// <paramref name="parentMasterId"/> is Guid.Empty for a list with no parent.
    /// </summary>
    private async Task<AppError?> CheckParentItemAsync(Guid parentMasterId, Guid? parentItemId, CancellationToken ct)
    {
        if (parentMasterId == Guid.Empty)
        {
            return parentItemId is null
                ? null
                : ParentItemError("This list does not hang off another list, so its values have no parent.");
        }

        if (parentItemId is not Guid parent)
        {
            string parentName = await _db.Masters.AsNoTracking()
                .Where(m => m.Id == parentMasterId).Select(m => m.Name).FirstOrDefaultAsync(ct) ?? "the parent list";

            return ParentItemError($"Choose which {parentName} value this belongs to.");
        }

        bool belongs = await _db.MasterItems.AnyAsync(i => i.Id == parent && i.MasterId == parentMasterId, ct);

        return belongs ? null : ParentItemError("That parent value is not in the parent list.");
    }

    private async Task FillParentMastersAsync(List<MasterDto> masters, CancellationToken ct)
    {
        Guid[] ids = masters.Where(m => m.ParentMasterId.HasValue)
            .Select(m => m.ParentMasterId!.Value).Distinct().ToArray();

        if (ids.Length == 0)
        {
            return;
        }

        var parents = await _db.Masters
            .AsNoTracking()
            .Where(m => ids.Contains(m.Id))
            .Select(m => new { m.Id, m.Code, m.Name })
            .ToListAsync(ct);

        foreach (MasterDto master in masters)
        {
            var parent = parents.FirstOrDefault(p => p.Id == master.ParentMasterId);
            master.ParentMasterCode = parent?.Code;
            master.ParentMasterName = parent?.Name;
        }
    }

    private async Task FillParentItemsAsync(List<MasterItemDto> items, CancellationToken ct)
    {
        Guid[] ids = items.Where(i => i.ParentItemId.HasValue)
            .Select(i => i.ParentItemId!.Value).Distinct().ToArray();

        if (ids.Length == 0)
        {
            return;
        }

        var parents = await _db.MasterItems
            .AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .Select(i => new { i.Id, i.Code, i.Label })
            .ToListAsync(ct);

        foreach (MasterItemDto item in items)
        {
            var parent = parents.FirstOrDefault(p => p.Id == item.ParentItemId);
            item.ParentCode = parent?.Code;
            item.ParentLabel = parent?.Label;
        }
    }

    private async Task<MasterItemDto> ItemDtoAsync(MasterItem item, CancellationToken ct)
    {
        MasterItemDto dto = new()
        {
            Id = item.Id,
            MasterId = item.MasterId,
            Code = item.Code,
            Label = item.Label,
            DisplayOrder = item.DisplayOrder,
            IsActive = item.IsActive,
            ParentItemId = item.ParentItemId
        };

        await FillParentItemsAsync([dto], ct);
        return dto;
    }
}
