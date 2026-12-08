using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration.Dtos;

namespace MySetu.FormEngine.Application.Configuration;

/// <summary>
/// Reads and writes a form's structure.
///
/// Two methods, because there are only two things anyone does with a definition:
/// render it, or replace it. Phase 4's drag-and-drop builder is a different way of
/// producing the same <see cref="SaveFormStructureRequest"/>; Phase 7's submission
/// validation reads the same contract the renderer does.
/// </summary>
public interface IFormStructureService
{
    /// <summary>
    /// The full definition, with dropdown choices already resolved from master data.
    /// Used by the end-user renderer and by the admin preview — the same payload for
    /// both, so the two can never drift apart.
    /// </summary>
    Task<Result<FormDefinitionContractDto>> GetContractAsync(Guid formId, CancellationToken ct = default);

    /// <summary>
    /// Addressed by module and form code rather than id, so a deep link into a form
    /// survives a configuration re-import between environments.
    /// </summary>
    Task<Result<FormDefinitionContractDto>> GetContractByCodeAsync(
        string moduleCode,
        string formCode,
        CancellationToken ct = default);

    /// <summary>
    /// Replaces the whole structure. Draft forms only: a published form's fields are
    /// frozen, because a submission mid-approval was filled against them.
    /// </summary>
    Task<Result<FormDefinitionContractDto>> SaveStructureAsync(
        Guid formId,
        SaveFormStructureRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// What the form should look like, and what its calculations come to, for the
    /// answers given.
    ///
    /// The SERVER's answer, which is the point. Angular runs the same logic while
    /// someone types so the form feels live, but Phase 7 stores what this returns —
    /// a rule enforced only in the browser is not enforced, and a total the browser
    /// worked out is a total the browser could have been told to lie about.
    /// </summary>
    Task<Result<EvaluateResponseDto>> EvaluateAsync(
        Guid formId,
        EvaluateRequest request,
        CancellationToken ct = default);
}
