using MySetu.FormEngine.Domain.Common;

namespace MySetu.FormEngine.Domain.Configuration;

/// <summary>
/// A business area an admin creates at runtime — "Safety Monthly Report",
/// "Vehicle Inspection", "Employee Training Request".
///
/// This row IS the module. There is no matching C# class, Angular component or
/// database table per module, and there never will be: the sidebar, the routes and
/// the permissions all read from here.
/// </summary>
public class Module : AuditableEntity
{
    /// <summary>Stable key (normalised by CodeRules). Also the URL segment.</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>
    /// Material icon name shown in the sidebar. A plain string rather than an enum
    /// so an admin can pick any icon without a code change.
    /// </summary>
    public string? Icon { get; set; }

    /// <summary>Sidebar ordering. Ties break on Name.</summary>
    public int DisplayOrder { get; set; }

    /// <summary>Inactive modules disappear from navigation but keep their data.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Phase 11 — show the module's published forms as a strip of tabs above the
    /// form, so a person can switch between them like the pages of one report (the
    /// legacy Safety Monthly Report). Presentation only: every form is still its own
    /// form with its own submissions. False for every existing module.
    /// </summary>
    public bool ShowFormsAsTabs { get; set; }

    public ICollection<FormDefinition> Forms { get; set; } = [];
}
