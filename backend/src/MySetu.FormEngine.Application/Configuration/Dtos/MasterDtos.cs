using System.ComponentModel.DataAnnotations;

namespace MySetu.FormEngine.Application.Configuration.Dtos;

public sealed class MasterDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public int ItemCount { get; set; }
    public int ActiveItemCount { get; set; }

    /// <summary>Phase 10 — the list this one hangs off (Area, for Sub-area).</summary>
    public Guid? ParentMasterId { get; set; }
    public string? ParentMasterCode { get; set; }
    public string? ParentMasterName { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }
}

public sealed class CreateMasterRequest
{
    [Required, MaxLength(50)]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Phase 10 — optional parent list.</summary>
    public Guid? ParentMasterId { get; set; }
}

public sealed class UpdateMasterRequest
{
    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Phase 10 — the parent list. Can be changed only while no value of this list
    /// names a parent value yet; after that it would orphan them.
    /// </summary>
    public Guid? ParentMasterId { get; set; }
}

public sealed class MasterItemDto
{
    public Guid Id { get; set; }
    public Guid MasterId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Phase 10 — the parent-list value this belongs to.</summary>
    public Guid? ParentItemId { get; set; }
    public string? ParentCode { get; set; }
    public string? ParentLabel { get; set; }
}

public sealed class CreateMasterItemRequest
{
    [Required, MaxLength(50)]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Label { get; set; } = string.Empty;

    [Range(0, 9999)]
    public int DisplayOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Phase 10 — required when the list has a parent list.</summary>
    public Guid? ParentItemId { get; set; }
}

public sealed class UpdateMasterItemRequest
{
    [Required, MaxLength(200)]
    public string Label { get; set; } = string.Empty;

    [Range(0, 9999)]
    public int DisplayOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Phase 10 — required when the list has a parent list.</summary>
    public Guid? ParentItemId { get; set; }
}

/// <summary>
/// The shape a dropdown consumes. Deliberately minimal — this endpoint will be
/// called once per dropdown per form render from Phase 3, so it carries no audit
/// columns and no inactive rows.
/// </summary>
public sealed class LookupOptionDto
{
    public string Value { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Phase 10 — the code of the parent-list value this option belongs to, for a
    /// list that hangs off another. A dependent dropdown offers the options whose
    /// ParentValue is the answer already given.
    ///
    /// Left out of the JSON when null. Options are inlined into every form contract,
    /// and the contract is hashed to find a submission's snapshot; writing a new null
    /// into every option would change every hash for nothing.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentValue { get; set; }
}
