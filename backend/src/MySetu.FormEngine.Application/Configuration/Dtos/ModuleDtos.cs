using System.ComponentModel.DataAnnotations;

namespace MySetu.FormEngine.Application.Configuration.Dtos;

public sealed class ModuleDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Icon { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Phase 11 — draw the module's forms as tabs above the form.</summary>
    public bool ShowFormsAsTabs { get; set; }

    /// <summary>Route segment derived from the code; Angular never builds it itself.</summary>
    public string RouteSegment { get; set; } = string.Empty;

    /// <summary>How many forms live in this module — shown in the admin list.</summary>
    public int FormCount { get; set; }

    public int PublishedFormCount { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }
}

public sealed class CreateModuleRequest
{
    [Required, MaxLength(50)]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [MaxLength(60)]
    public string? Icon { get; set; }

    [Range(0, 9999)]
    public int DisplayOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Phase 11 — draw the module's forms as tabs above the form.</summary>
    public bool ShowFormsAsTabs { get; set; }
}

/// <summary>
/// Code is absent on purpose: it is the stable key other rows and URLs point at, so
/// it is set once at creation and never edited.
/// </summary>
public sealed class UpdateModuleRequest
{
    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [MaxLength(60)]
    public string? Icon { get; set; }

    [Range(0, 9999)]
    public int DisplayOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Phase 11 — draw the module's forms as tabs above the form.</summary>
    public bool ShowFormsAsTabs { get; set; }
}

/// <summary>
/// What the sidebar needs, and nothing more. One small request on app start rather
/// than the full admin list.
/// </summary>
public sealed class ModuleNavigationDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Icon { get; set; }
    public string RouteSegment { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }

    /// <summary>Phase 11 — the form page draws <see cref="Forms"/> as tabs.</summary>
    public bool ShowFormsAsTabs { get; set; }

    public List<FormNavigationDto> Forms { get; set; } = [];
}

public sealed class FormNavigationDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int DisplayOrder { get; set; }
}

/// <summary>Body of the drag-to-reorder call: the ids in their new order.</summary>
public sealed class ReorderRequest
{
    [Required, MinLength(1)]
    public List<Guid> OrderedIds { get; set; } = [];
}

/// <summary>Shared body for every activate/deactivate endpoint.</summary>
public sealed class SetActiveRequest
{
    public bool IsActive { get; set; }
}
