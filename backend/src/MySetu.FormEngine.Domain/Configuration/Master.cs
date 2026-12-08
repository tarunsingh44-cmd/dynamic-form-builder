using MySetu.FormEngine.Domain.Common;

namespace MySetu.FormEngine.Domain.Configuration;

/// <summary>
/// A named list of values an admin maintains — Department, Incident Type, Training
/// Type, Work Permit Type. One table holds every list; there is no Department table
/// and no IncidentType table.
///
/// From Phase 3 a dropdown field points at a master by <see cref="Code"/> instead of
/// carrying its options, so adding a department is data entry, not a release.
/// </summary>
public class Master : AuditableEntity
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Phase 10 — the list this one hangs off. Sub-area hangs off Area, Location off
    /// Sub-area. Each value of this list then names the value of the parent list it
    /// belongs to (<see cref="MasterItem.ParentItemId"/>), which is what lets a form
    /// offer only the sub-areas of the area already chosen.
    ///
    /// A column rather than a separate "relationship" table: a list has at most one
    /// parent, and saying so in the schema is what keeps it that way.
    /// </summary>
    public Guid? ParentMasterId { get; set; }

    public ICollection<MasterItem> Items { get; set; } = [];
}

/// <summary>
/// One value in a master list.
///
/// <see cref="Code"/> is what gets written into submission data; <see cref="Label"/>
/// is what the user sees. They are separate on purpose: renaming "Maintenance" to
/// "Maintenance &amp; Utilities" must not rewrite history in submissions that already
/// stored the value.
/// </summary>
public class MasterItem : AuditableEntity
{
    public Guid MasterId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public int DisplayOrder { get; set; }

    /// <summary>
    /// Deactivating hides an item from new entries while leaving old submissions
    /// that reference it readable. This is why items are never hard-deleted in
    /// practice, even though delete exists.
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Phase 10 — the value of the PARENT list this value belongs to: the Area a
    /// Sub-area sits in. Only meaningful when the list has a parent list; the service
    /// refuses a parent value from any other list.
    /// </summary>
    public Guid? ParentItemId { get; set; }

    public Master? Master { get; set; }
}
