using System.ComponentModel.DataAnnotations;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Application.Configuration.Dtos;

public sealed class FormDefinitionDto
{
    public Guid Id { get; set; }
    public Guid ModuleId { get; set; }
    public string ModuleCode { get; set; } = string.Empty;
    public string ModuleName { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Instructions { get; set; }

    public FormStatus Status { get; set; }
    public bool IsActive { get; set; }
    public int DisplayOrder { get; set; }

    public DateTimeOffset? PublishedAtUtc { get; set; }

    /// <summary>
    /// Computed server-side from the lifecycle rules rather than re-derived in
    /// Angular, so the builder's toolbar and the API can never disagree.
    /// </summary>
    public bool CanEditStructure { get; set; }
    public bool CanPublish { get; set; }
    public bool CanRevertToDraft { get; set; }
    public bool CanAcceptSubmissions { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }
}

public sealed class CreateFormRequest
{
    [Required]
    public Guid ModuleId { get; set; }

    [Required, MaxLength(50)]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [MaxLength(2000)]
    public string? Instructions { get; set; }

    [Range(0, 9999)]
    public int DisplayOrder { get; set; }
}

/// <summary>
/// Moving a form to another module is allowed while it is a draft — an admin who
/// filed it under the wrong module should not have to recreate it.
/// </summary>
public sealed class UpdateFormRequest
{
    [Required]
    public Guid ModuleId { get; set; }

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [MaxLength(2000)]
    public string? Instructions { get; set; }

    [Range(0, 9999)]
    public int DisplayOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>Filters for the admin form list. Every one of them is optional.</summary>
public sealed class FormQuery
{
    public Guid? ModuleId { get; set; }
    public FormStatus? Status { get; set; }
    public bool? IsActive { get; set; }
}
