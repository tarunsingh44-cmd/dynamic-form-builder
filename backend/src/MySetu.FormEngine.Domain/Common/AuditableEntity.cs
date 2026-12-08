namespace MySetu.FormEngine.Domain.Common;

/// <summary>
/// Base for every configuration and runtime entity that needs audit + soft delete.
/// </summary>
public abstract class AuditableEntity : BaseEntity, IAuditable, ISoftDeletable
{
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }
    public Guid? ModifiedBy { get; set; }

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public Guid? DeletedBy { get; set; }
}
