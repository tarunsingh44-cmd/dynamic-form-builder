using MySetu.FormEngine.Domain.Common;

namespace MySetu.FormEngine.Domain.Submissions;

/// <summary>
/// A frozen copy of one form's structure, kept so submissions made against it stay
/// readable after the structure moves on.
///
/// Why this exists: the engine lets an admin revert a published form to draft, edit
/// it and publish again. That is a good feature and it is also a loaded gun — rename
/// <c>daysLost</c> to <c>daysAbsent</c> and every incident report already in the
/// database still holds its answer under the old key, while the live definition asks
/// for the new one. The answer is not lost, but nothing knows how to show it. Every
/// system that skips this ends up discovering it the same way: an auditor opens a
/// two-year-old record and half of it is blank.
///
/// Why it is a table of its own rather than a column on the submission: a thousand
/// incident reports filed against the same unchanged structure would otherwise carry
/// a thousand identical 30 KB copies. Here they share one row, found by the hash of
/// the structure itself, so a snapshot costs nothing until somebody actually changes
/// the form.
///
/// It is written once and never updated. <see cref="AuditedEntity"/> rather than
/// <see cref="AuditableEntity"/>: there is no such thing as deleting one while a
/// submission still points at it.
/// </summary>
public class FormSnapshot : AuditedEntity
{
    public Guid FormId { get; set; }

    /// <summary>
    /// SHA-256 of the canonical contract JSON, lower-case hex. The identity of a
    /// structure: same bytes, same hash, same row.
    /// </summary>
    public string StructureHash { get; set; } = string.Empty;

    /// <summary>
    /// The full definition contract as the API serves it — sections, rows, fields,
    /// resolved master options, rules.
    ///
    /// Resolved options matter: a master item deactivated next year should still
    /// render its label on a submission filed this year, and it will, because the
    /// label is in here rather than being looked up again at read time.
    /// </summary>
    public string ContractJson { get; set; } = string.Empty;

    /// <summary>
    /// Copied off the form when the snapshot is taken, so a support query can find
    /// a snapshot without joining back to a form that may since have been renamed.
    /// </summary>
    public string FormCode { get; set; } = string.Empty;

    public string FormName { get; set; } = string.Empty;
}
