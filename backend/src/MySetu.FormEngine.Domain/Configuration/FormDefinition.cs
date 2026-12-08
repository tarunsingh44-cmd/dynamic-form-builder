using MySetu.FormEngine.Domain.Common;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Domain.Configuration;

/// <summary>
/// A form an admin designs inside a module. Phase 2 creates the row and its
/// lifecycle; Phase 3 hangs sections, rows and fields off it, Phase 5 rules and
/// calculations, Phase 6 a workflow, and Phase 7 submissions point back at it.
///
/// Nothing here is business-specific. "Accident Report" and "Vehicle Inspection"
/// differ only by the values in these columns and the rows that reference them.
/// </summary>
public class FormDefinition : AuditableEntity
{
    public Guid ModuleId { get; set; }

    /// <summary>Unique within its module, so two modules may both have a "MONTHLY".</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>
    /// Shown above the form for the person filling it in — the legacy Safety Monthly
    /// Report carried this kind of guidance as static text on each tab.
    /// </summary>
    public string? Instructions { get; set; }

    public FormStatus Status { get; set; } = FormStatus.Draft;

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTimeOffset? PublishedAtUtc { get; set; }

    public Guid? PublishedBy { get; set; }

    /// <summary>
    /// Phase 9 — draw the sections as tabs rather than one under another.
    ///
    /// A presentation choice, not a structural one: the same sections, rows, fields
    /// and rules either way, and a submission's answers are identical whichever is
    /// chosen. It exists because the legacy Safety Monthly Report is thirteen tabs,
    /// and thirteen stacked sections is a page nobody scrolls to the end of. Any
    /// form can use it; nothing about it knows which form it is on.
    /// </summary>
    public bool ShowSectionsAsTabs { get; set; }

    public Module? Module { get; set; }
}
