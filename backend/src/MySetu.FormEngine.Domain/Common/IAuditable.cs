namespace MySetu.FormEngine.Domain.Common;

/// <summary>
/// Implemented by anything the auditing interceptor should stamp.
/// The interceptor fills these in on SaveChanges; application code never sets them.
/// </summary>
public interface IAuditable
{
    DateTimeOffset CreatedAtUtc { get; set; }
    Guid? CreatedBy { get; set; }
    DateTimeOffset? ModifiedAtUtc { get; set; }
    Guid? ModifiedBy { get; set; }
}

/// <summary>
/// Configuration rows are never hard-deleted: a published form may already be
/// referenced by submissions. Deletes are logical, and a global query filter
/// hides them from every read.
/// </summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
    DateTimeOffset? DeletedAtUtc { get; set; }
    Guid? DeletedBy { get; set; }
}
