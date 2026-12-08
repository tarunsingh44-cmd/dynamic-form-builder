namespace MySetu.FormEngine.Domain.Enums;

/// <summary>
/// The field types the engine can render. This enum IS the extension point: adding
/// a type here plus one Angular component in the registry gives every form in the
/// product a new capability, with no change to the renderer and no change to any
/// business module.
///
/// Layout is deliberately absent. Sections, rows and columns are structure, held in
/// their own tables, not field types — which is what keeps the grid simple and stops
/// anyone nesting a section inside a textbox.
///
/// Stored as text: configuration tables get read by people.
/// </summary>
public enum ComponentType
{
    /// <summary>Single-line text.</summary>
    Textbox = 0,

    /// <summary>Multi-line text.</summary>
    Textarea = 1,

    /// <summary>Whole numbers only.</summary>
    Number = 2,

    /// <summary>Numbers with a configurable number of decimal places.</summary>
    Decimal = 3,

    /// <summary>Date without a time component.</summary>
    Date = 4,

    /// <summary>Single choice from a master list or from static options.</summary>
    Dropdown = 5,

    /// <summary>A single true/false box.</summary>
    Checkbox = 6,

    /// <summary>Single choice shown inline, from a master list or static options.</summary>
    Radio = 7,

    /// <summary>
    /// A repeating grid. The ONLY type that contains other fields: its columns are
    /// ordinary fields whose ParentFieldId points at it, so a column gets every
    /// component type, every validation rule and every master list for free.
    ///
    /// Its answer is an array of objects rather than a single value, which is the
    /// one place the submission shape stops being flat.
    /// </summary>
    Table = 8,

    /// <summary>
    /// Phase 10 — a person: the responsible person, the area owner, the witness.
    /// The answer is the person's user id; the choices are the active users, narrowed
    /// to one role when the field says so. An approval step can be routed to whoever
    /// is chosen here.
    /// </summary>
    User = 9
}

/// <summary>
/// Which component types draw their choices from a list. Used by the save-time
/// validation so a dropdown can never be published with nothing to choose from.
/// </summary>
public static class ComponentTypeTraits
{
    public static bool NeedsOptions(ComponentType type)
        => type is ComponentType.Dropdown or ComponentType.Radio;

    /// <summary>Numeric types accept Minimum/Maximum; the rest ignore them.</summary>
    public static bool IsNumeric(ComponentType type)
        => type is ComponentType.Number or ComponentType.Decimal;

    /// <summary>Text types accept MinLength/MaxLength.</summary>
    public static bool IsText(ComponentType type)
        => type is ComponentType.Textbox or ComponentType.Textarea;

    /// <summary>
    /// A checkbox is always answered — false is an answer — so "required" on one
    /// means "must be ticked", and the renderer handles it separately.
    /// </summary>
    public static bool IsBoolean(ComponentType type) => type is ComponentType.Checkbox;

    /// <summary>A type that holds other fields. Today that is Table, and only Table.</summary>
    public static bool IsContainer(ComponentType type) => type is ComponentType.Table;

    /// <summary>
    /// What may appear as a table column.
    ///
    /// Textarea and Radio are excluded on layout grounds — one is too tall for a
    /// cell, the other too wide — and Table is excluded because a grid inside a grid
    /// is a spreadsheet, which is a different product. Deliberately a set rather than
    /// a chain of ifs, so changing the answer is changing one line.
    /// </summary>
    public static bool CanBeTableColumn(ComponentType type)
        => type is ComponentType.Textbox
            or ComponentType.Number
            or ComponentType.Decimal
            or ComponentType.Date
            or ComponentType.Dropdown
            or ComponentType.Checkbox
            or ComponentType.User;
}
