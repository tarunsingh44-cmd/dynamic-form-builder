using System.ComponentModel.DataAnnotations;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;

namespace MySetu.FormEngine.Application.Configuration.Dtos;

// ---------------------------------------------------------------------------
// READ CONTRACT
//
// One payload that describes a whole form. It is what DynamicFormRenderer
// consumes, and it is the SAME payload for the admin's preview and for the end
// user filling the form in — which is what stops the two rendering paths drifting
// apart. Phase 4's builder edits this shape; Phase 5 adds rules and calculations
// to it; Phase 7's submission is validated against it.
// ---------------------------------------------------------------------------

public sealed class FormDefinitionContractDto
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

    /// <summary>Computed server-side; the builder toolbar reads these, never re-derives them.</summary>
    public bool CanEditStructure { get; set; }
    public bool CanAcceptSubmissions { get; set; }

    public List<FormSectionDto> Sections { get; set; } = [];

    /// <summary>
    /// Phase 9 — draw the sections as tabs.
    ///
    /// Left out of the JSON when false, deliberately. Every submission's snapshot is
    /// found by hashing this contract; writing a new "false" into every form's JSON
    /// would change every hash, and every record filed before Phase 9 would start
    /// saying "the form has been changed since" when nothing about it had.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowSectionsAsTabs { get; set; }

    /// <summary>Convenience for the client: total fields across every section.</summary>
    public int FieldCount { get; set; }

    /// <summary>
    /// The rules, in the order they are applied. Part of the definition because the
    /// renderer cannot draw the form correctly without them — a field a rule hides
    /// on load must never flash into view first.
    /// </summary>
    public List<FormRuleDto> Rules { get; set; } = [];
}

public sealed class FormSectionDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsCollapsible { get; set; }
    public bool IsCollapsedByDefault { get; set; }
    public List<FormRowDto> Rows { get; set; } = [];
}

public sealed class FormRowDto
{
    public Guid Id { get; set; }
    public int DisplayOrder { get; set; }
    public List<FormFieldDto> Fields { get; set; } = [];
}

public sealed class FormFieldDto
{
    public Guid Id { get; set; }
    public ComponentType ComponentType { get; set; }
    public string FieldName { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string? Placeholder { get; set; }
    public string? HelpText { get; set; }
    public string? DefaultValue { get; set; }

    public bool IsRequired { get; set; }
    public bool IsReadOnly { get; set; }
    public bool IsHidden { get; set; }

    public int ColumnSpan { get; set; }
    public int DisplayOrder { get; set; }

    public string? MasterCode { get; set; }

    /// <summary>
    /// Choices, already resolved. When the field points at a master list the server
    /// has looked it up and inlined the active values here, so the renderer issues
    /// ONE request to draw a whole form rather than one per dropdown.
    ///
    /// The trade-off is payload size on a form with several large lists; if that
    /// ever bites, the field keeps its MasterCode so the client can switch to
    /// fetching on demand without a schema change.
    /// </summary>
    public List<LookupOptionDto> Options { get; set; } = [];

    public FieldValidationDto Validation { get; set; } = new();

    /// <summary>Table settings, or column settings when this field is a column.</summary>
    public TableConfigDto Table { get; set; } = new();

    /// <summary>
    /// The columns, when ComponentType is Table. Empty otherwise — and a column
    /// never has columns of its own, because the validator refuses a nested table.
    /// </summary>
    public List<FormFieldDto> Columns { get; set; } = [];

    /// <summary>The formula this field computes itself from, or null.</summary>
    public string? Formula { get; set; }

    /// <summary>
    /// True when a formula drives this field. The renderer reads THIS rather than
    /// re-deriving it from Formula, so a later phase can add another reason a field
    /// is computed without every client learning about it.
    /// </summary>
    public bool IsCalculated { get; set; }

    // Phase 10. Each is left out of the JSON when empty: the contract is hashed to
    // find a submission's snapshot, and a new null on every field of every form would
    // change every hash for nothing.

    /// <summary>Cascading choice: the field whose answer narrows this one's options.</summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? DependsOn { get; set; }

    /// <summary>User field: only people holding this role are offered.</summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? UserRoleId { get; set; }

    /// <summary>The role's name, for the builder and for people reading the form.</summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? UserRoleName { get; set; }
}

/// <summary>
/// Settings that only mean something to a table or to one of its columns.
///
/// Both live in one DTO rather than two because they share a storage column, and
/// splitting them would mean the client deciding which shape to send based on the
/// component type — a decision it would get wrong the first time a column type
/// changed.
/// </summary>
public sealed class TableConfigDto
{
    // ---- table only

    /// <summary>
    /// Rows present when the form opens.
    ///
    /// A seed count, NOT a requirement: a table becomes mandatory by being marked
    /// required, or by a rule requiring it, exactly like every other field. Phase 7
    /// enforces it that way — see SubmissionValidator.
    /// </summary>
    public int? MinRows { get; set; }

    /// <summary>Refuses an add beyond this many rows. Null means no ceiling.</summary>
    public int? MaxRows { get; set; }

    public bool AllowAddRows { get; set; } = true;

    public bool AllowDeleteRows { get; set; } = true;

    /// <summary>"Add material", rather than a generic "Add row".</summary>
    public string? AddRowLabel { get; set; }

    // ---- column only

    /// <summary>
    /// Sums this column under the grid. Numeric columns only — the validator
    /// refuses it elsewhere, because a total of a date is not a thing.
    /// </summary>
    public bool ShowTotal { get; set; }
}

/// <summary>
/// The MVP validation set, exactly as the spec lists it. A sparse bag: only the
/// entries that mean something for the component's type are ever populated.
/// </summary>
public sealed class FieldValidationDto
{
    public int? MinLength { get; set; }
    public int? MaxLength { get; set; }
    public decimal? Minimum { get; set; }
    public decimal? Maximum { get; set; }

    /// <summary>Decimal fields only. Defaults to 2 when not set.</summary>
    public int? DecimalPlaces { get; set; }
}

// ---------------------------------------------------------------------------
// WRITE CONTRACT
//
// The whole structure is replaced in one call. That is deliberate: it is exactly
// what the Phase 4 builder produces when the admin hits Save, it makes reordering
// and moving fields between rows trivial, and it removes a whole class of partial
// update bugs. Nothing references a section/row/field by id, so replacing them is
// safe — a submission records answers against the FIELD NAME.
// ---------------------------------------------------------------------------

public sealed class SaveFormStructureRequest
{
    [Required]
    public List<SaveSectionRequest> Sections { get; set; } = [];

    /// <summary>
    /// Rules travel with the structure, in the same call.
    ///
    /// Separately would mean a window where a form has new fields and old rules
    /// pointing at names that no longer exist — and a rule that silently does
    /// nothing is worse than one that refuses to save.
    /// </summary>
    public List<SaveRuleRequest> Rules { get; set; } = [];

    /// <summary>
    /// Phase 9 — draw the sections as tabs. Null leaves the current setting alone,
    /// so a client written before Phase 9 (the seed tool, a script) cannot switch
    /// it off just by saving a structure that does not mention it.
    /// </summary>
    public bool? ShowSectionsAsTabs { get; set; }
}

public sealed class SaveSectionRequest
{
    [Required, MaxLength(50)]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [Range(0, 9999)]
    public int DisplayOrder { get; set; }

    public bool IsCollapsible { get; set; }
    public bool IsCollapsedByDefault { get; set; }

    public List<SaveRowRequest> Rows { get; set; } = [];
}

public sealed class SaveRowRequest
{
    [Range(0, 9999)]
    public int DisplayOrder { get; set; }

    public List<SaveFieldRequest> Fields { get; set; } = [];
}

public sealed class SaveFieldRequest
{
    [Required]
    public ComponentType ComponentType { get; set; }

    [Required, MaxLength(64)]
    public string FieldName { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Label { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Placeholder { get; set; }

    [MaxLength(500)]
    public string? HelpText { get; set; }

    [MaxLength(500)]
    public string? DefaultValue { get; set; }

    public bool IsRequired { get; set; }
    public bool IsReadOnly { get; set; }
    public bool IsHidden { get; set; }

    /// <summary>1 to 12 columns of the grid.</summary>
    [Range(1, 12)]
    public int ColumnSpan { get; set; } = 12;

    [Range(0, 9999)]
    public int DisplayOrder { get; set; }

    /// <summary>Dropdown/Radio: read choices from this master list.</summary>
    [MaxLength(50)]
    public string? MasterCode { get; set; }

    /// <summary>Dropdown/Radio: fixed choices, when a master list would be overkill.</summary>
    public List<LookupOptionDto> StaticOptions { get; set; } = [];

    public FieldValidationDto Validation { get; set; } = new();

    /// <summary>Table settings, or column settings when this field is a column.</summary>
    public TableConfigDto Table { get; set; } = new();

    /// <summary>
    /// The columns, when ComponentType is Table. The validator refuses columns on
    /// anything else, and refuses a column that is itself a table.
    /// </summary>
    public List<SaveFieldRequest> Columns { get; set; } = [];

    /// <summary>A formula, on a Number or Decimal field only.</summary>
    [MaxLength(500)]
    public string? Formula { get; set; }

    /// <summary>Phase 10 — cascading choice: the field this one's options depend on.</summary>
    [MaxLength(64)]
    public string? DependsOn { get; set; }

    /// <summary>Phase 10 — User field: offer only people holding this role.</summary>
    public Guid? UserRoleId { get; set; }
}


// ---------------------------------------------------------------------------
// PHASE 6 — rules
//
// A rule is stored beside the structure rather than inside it, because it spans
// the structure: one condition drives fields in three different sections. The
// save endpoint takes both together so a form is never briefly saved with new
// fields and old rules pointing at names that no longer exist.
// ---------------------------------------------------------------------------

public sealed class RuleConditionDto
{
    [Required, MaxLength(FieldNameMaxLength)]
    public string Field { get; set; } = string.Empty;

    public ConditionOperator Operator { get; set; }

    [MaxLength(500)]
    public string? Value { get; set; }

    /// <summary>For IsOneOf only.</summary>
    public List<string> Values { get; set; } = [];

    private const int FieldNameMaxLength = 64;
}

public sealed class ConditionGroupDto
{
    public RuleConditionDto? Condition { get; set; }

    public List<ConditionGroupDto> All { get; set; } = [];

    public List<ConditionGroupDto> Any { get; set; } = [];
}

public sealed class RuleActionDto
{
    public RuleTargetKind Kind { get; set; }

    [Required, MaxLength(64)]
    public string Target { get; set; } = string.Empty;

    public RuleAction Action { get; set; }
}

public sealed class FormRuleDto
{
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int Priority { get; set; }

    public bool IsActive { get; set; } = true;

    public ConditionGroupDto Condition { get; set; } = new();

    public List<RuleActionDto> Actions { get; set; } = [];
}

public sealed class SaveRuleRequest
{
    [Required, MaxLength(50)]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [Range(0, 9999)]
    public int Priority { get; set; }

    public bool IsActive { get; set; } = true;

    public ConditionGroupDto Condition { get; set; } = new();

    public List<RuleActionDto> Actions { get; set; } = [];
}

// ---------------------------------------------------------------------------
// PHASE 6 — evaluation
//
// The server's answer to "given these answers, what should the form look like and
// what do the formulas come to". Angular asks it as a check; Phase 7 asks it at
// submit and stores what it says. A rule enforced only in Angular is not enforced.
// ---------------------------------------------------------------------------

public sealed class EvaluateRequest
{
    /// <summary>Answers keyed by field name. A table's answer is a list of rows.</summary>
    public Dictionary<string, object?> Answers { get; set; } = [];
}

public sealed class FieldStateDto
{
    public string FieldName { get; set; } = string.Empty;

    public bool IsVisible { get; set; } = true;
    public bool IsRequired { get; set; }
    public bool IsReadOnly { get; set; }
}

public sealed class EvaluateResponseDto
{
    /// <summary>Computed values, keyed by field name, as invariant strings.</summary>
    public Dictionary<string, string?> Calculated { get; set; } = [];

    /// <summary>Every field's state after the rules have been applied.</summary>
    public List<FieldStateDto> Fields { get; set; } = [];

    /// <summary>Section codes that rules have hidden.</summary>
    public List<string> HiddenSections { get; set; } = [];

    /// <summary>The order the calculated fields were worked out in. For support.</summary>
    public List<string> EvaluationOrder { get; set; } = [];
}
