namespace MySetu.FormEngine.Domain.Common;

/// <summary>
/// Audit stamps, but deliberately NO soft delete — the difference from
/// <see cref="AuditableEntity"/>, and the reason both exist.
///
/// Use this for rows that are replaced wholesale rather than retired: a form's
/// sections, rows and fields. Every save from the builder rewrites the whole
/// structure, so soft-deleting would pile up a dead row for every field the admin
/// ever moved, and the tables would grow without limit for no benefit.
///
/// It is safe here precisely because nothing points at these rows by id. A
/// submission records answers against the FIELD NAME, not the field's primary key,
/// so deleting the row does not orphan anything — which is also why a field name
/// is permanent once created.
///
/// Anything a submission does reference — the form itself, a module, a master value
/// — must stay on <see cref="AuditableEntity"/> and be soft-deleted.
/// </summary>
public abstract class AuditedEntity : BaseEntity, IAuditable
{
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }
    public Guid? ModifiedBy { get; set; }
}
