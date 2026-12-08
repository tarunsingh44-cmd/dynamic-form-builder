using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration.Dtos;

namespace MySetu.FormEngine.Application.Configuration;

/// <summary>
/// Modules. One service for every module that will ever exist — creating "Vehicle
/// Inspection" calls the same CreateAsync as creating "Safety Monthly Report".
/// </summary>
public interface IModuleService
{
    Task<Result<PagedResult<ModuleDto>>> SearchAsync(PagedRequest request, bool? isActive, CancellationToken ct = default);

    Task<Result<ModuleDto>> GetAsync(Guid id, CancellationToken ct = default);

    Task<Result<ModuleDto>> GetByCodeAsync(string code, CancellationToken ct = default);

    Task<Result<ModuleDto>> CreateAsync(CreateModuleRequest request, CancellationToken ct = default);

    Task<Result<ModuleDto>> UpdateAsync(Guid id, UpdateModuleRequest request, CancellationToken ct = default);

    Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);

    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);

    Task<Result> ReorderAsync(IReadOnlyList<Guid> orderedIds, CancellationToken ct = default);

    /// <summary>
    /// Active modules with their published, active forms — what the sidebar renders.
    /// This is the call that makes "module names come from the database" true.
    /// </summary>
    Task<Result<IReadOnlyList<ModuleNavigationDto>>> GetNavigationAsync(CancellationToken ct = default);
}

public interface IFormDefinitionService
{
    Task<Result<PagedResult<FormDefinitionDto>>> SearchAsync(PagedRequest request, FormQuery query, CancellationToken ct = default);

    Task<Result<FormDefinitionDto>> GetAsync(Guid id, CancellationToken ct = default);

    Task<Result<FormDefinitionDto>> CreateAsync(CreateFormRequest request, CancellationToken ct = default);

    Task<Result<FormDefinitionDto>> UpdateAsync(Guid id, UpdateFormRequest request, CancellationToken ct = default);

    Task<Result<FormDefinitionDto>> PublishAsync(Guid id, CancellationToken ct = default);

    Task<Result<FormDefinitionDto>> RevertToDraftAsync(Guid id, CancellationToken ct = default);

    Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);

    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IMasterDataService
{
    Task<Result<PagedResult<MasterDto>>> SearchAsync(PagedRequest request, bool? isActive, CancellationToken ct = default);

    Task<Result<MasterDto>> GetAsync(Guid id, CancellationToken ct = default);

    Task<Result<MasterDto>> CreateAsync(CreateMasterRequest request, CancellationToken ct = default);

    Task<Result<MasterDto>> UpdateAsync(Guid id, UpdateMasterRequest request, CancellationToken ct = default);

    Task<Result> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);

    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);

    Task<Result<PagedResult<MasterItemDto>>> SearchItemsAsync(Guid masterId, PagedRequest request, CancellationToken ct = default);

    Task<Result<MasterItemDto>> CreateItemAsync(Guid masterId, CreateMasterItemRequest request, CancellationToken ct = default);

    Task<Result<MasterItemDto>> UpdateItemAsync(Guid masterId, Guid itemId, UpdateMasterItemRequest request, CancellationToken ct = default);

    Task<Result> SetItemActiveAsync(Guid masterId, Guid itemId, bool isActive, CancellationToken ct = default);

    Task<Result> DeleteItemAsync(Guid masterId, Guid itemId, CancellationToken ct = default);

    /// <summary>
    /// Active options for one master, addressed by code rather than id — a form
    /// definition stores the code, so the renderer never has to resolve an id first.
    /// </summary>
    Task<Result<IReadOnlyList<LookupOptionDto>>> GetLookupAsync(string masterCode, CancellationToken ct = default);
}
