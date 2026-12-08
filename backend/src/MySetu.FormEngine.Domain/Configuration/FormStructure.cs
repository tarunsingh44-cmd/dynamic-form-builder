using MySetu.FormEngine.Domain.Common;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Domain.Configuration;

/// <summary>
/// A titled block of a form — "Man Power", "Accident / Incident". In the legacy
/// Safety Monthly Report these were tabs; here they are rows in one table, which is
/// why adding a fourteenth section is data entry rather than a release.
/// </summary>
public class FormSection : AuditedEntity
{
    public Guid FormDefinitionId { get; set; }

    /// <summary>Stable key, unique within the form. Phase 5 rules may target it.</summary>
    public string Code { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int DisplayOrder { get; set; }

    /// <summary>Long forms collapse their sections; short ones usually should not.</summary>
    public bool IsCollapsible { get; set; }

    /// <summary>Collapsed on first render. Only meaningful when collapsible.</summary>
    public bool IsCollapsedByDefault { get; set; }

    public FormDefinition? FormDefinition { get; set; }
    public ICollection<FormRow> Rows { get; set; } = [];
}

/// <summary>
/// One horizontal line inside a section. Fields sit in a row and claim a number of
/// the 12 columns each.
///
/// A row exists as its own row in the database rather than as a number on the field
/// because that is what makes the Phase 4 builder's drag-and-drop honest: moving a
/// field between rows is a foreign key change, not a recalculation of everyone's
/// position.
/// </summary>
public class FormRow : AuditedEntity
{
    public Guid FormSectionId { get; set; }

    public int DisplayOrder { get; set; }

    public FormSection? FormSection { get; set; }
    public ICollection<FormField> Fields { get; set; } = [];
}

/// <summary>
/// One input on the form.
///
/// There is no AccidentDateField or VehicleNumberField class and there never will
/// be: "Vehicle Number" is a row here with ComponentType.Textbox.
/// </summary>
public class FormField : AuditedEntity
{
    /// <summary>
    /// Denormalised from the row's section deliberately: field names must be unique
    /// per FORM, and enforcing that with a database index needs the form id on the
    /// row itself. The service keeps it in step on every save.
    /// </summary>
    public Guid FormDefinitionId { get; set; }

    /// <summary>
    /// The row this field sits in — NULL when the field is a table column, because a
    /// column belongs to its table, not to the grid the table sits on.
    ///
    /// Exactly one of FormRowId and ParentFieldId is set. That is a check constraint
    /// in the database, not a convention: a field belonging to both would appear
    /// twice on the form and once in the submission, and nothing in code would notice.
    /// </summary>
    public Guid? FormRowId { get; set; }

    /// <summary>
    /// The table field this field is a column of. NULL for an ordinary field.
    ///
    /// Columns are FormField rows rather than a separate table on purpose: a column
    /// then inherits every component type, every validation rule, every master list
    /// and every renderer component the engine already has. A FormTableColumn entity
    /// would have had to grow all of that again, and then drift from it.
    /// </summary>
    public Guid? ParentFieldId { get; set; }

    public ComponentType ComponentType { get; set; }

    /// <summary>The key the answer is stored under. Never editable after creation.</summary>
    public string FieldName { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public string? Placeholder { get; set; }

    public string? HelpText { get; set; }

    /// <summary>Stored as text and converted by the renderer to suit the type.</summary>
    public string? DefaultValue { get; set; }

    public bool IsRequired { get; set; }

    public bool IsReadOnly { get; set; }

    /// <summary>
    /// Hidden from the start. Phase 5 rules flip this at runtime without changing
    /// the stored definition.
    /// </summary>
    public bool IsHidden { get; set; }

    /// <summary>Width in a 12-column grid. 12 is full width, 6 is half.</summary>
    public int ColumnSpan { get; set; } = 12;

    public int DisplayOrder { get; set; }

    /// <summary>
    /// For Dropdown and Radio: the master list to read options from. When set, the
    /// options come from master data at render time; when null, StaticOptionsJson
    /// is used instead.
    /// </summary>
    public string? MasterCode { get; set; }

    /// <summary>
    /// Static choices as JSON, for the handful of lists too small to deserve a
    /// master ("Yes / No"). JSONB because the shape is a list of pairs, not columns.
    /// </summary>
    public string? StaticOptionsJson { get; set; }

    /// <summary>
    /// Validation settings as JSON: minLength, maxLength, minimum, maximum,
    /// decimalPlaces. A sparse bag rather than five mostly-NULL columns, because
    /// minLength is meaningless on a checkbox and minimum is meaningless on text.
    /// </summary>
    public string? ValidationJson { get; set; }

    /// <summary>
    /// A formula this field computes itself from, e.g. "quantity * rate" or
    /// "sum(lineItems.amount) * 1.18". Null for an ordinary input.
    ///
    /// A property on a numeric field rather than a component type of its own: a
    /// "Total Cost" IS a decimal field, it just happens to work itself out. Giving
    /// it a type would mean a second component, a second set of validation rules and
    /// a second thing to remember in the builder, all to express the same input.
    ///
    /// A field with a formula is read-only by construction — the engine sets the
    /// value, so letting someone type over it would mean the stored answer and the
    /// formula disagreeing with no way to tell which was meant.
    /// </summary>
    public string? Formula { get; set; }

    /// <summary>
    /// Table settings as JSON. On a Table field: minRows, maxRows, allowAddRows,
    /// allowDeleteRows, addRowLabel. On a COLUMN: showTotal.
    ///
    /// One sparse bag again, for the same reason ValidationJson is one: these mean
    /// nothing on the six field types that are neither a table nor inside one, and
    /// five mostly-NULL columns would say so less clearly than a NULL here does.
    /// </summary>
    public string? TableConfigJson { get; set; }

    /// <summary>
    /// Phase 10 — cascading choices. The field name of another choice field whose
    /// answer narrows this one's options: a Sub-area dropdown that depends on the
    /// Area dropdown offers only the sub-areas of the area chosen.
    ///
    /// Inside a table it may name a column of the same table (the row's own choice)
    /// or a field outside it. Its list must be a child list of the other field's list;
    /// the save refuses anything else, so the filter can never silently match nothing.
    /// </summary>
    public string? DependsOn { get; set; }

    /// <summary>
    /// Phase 10 — for a User field: only people holding this role are offered.
    /// Null offers every active person. An id rather than a name, so renaming the
    /// role does not quietly empty the list.
    /// </summary>
    public Guid? UserRoleId { get; set; }

    public FormRow? FormRow { get; set; }
    public FormDefinition? FormDefinition { get; set; }

    public FormField? ParentField { get; set; }

    /// <summary>The columns, when this field is a Table. Empty for every other type.</summary>
    public ICollection<FormField> Columns { get; set; } = [];
}
