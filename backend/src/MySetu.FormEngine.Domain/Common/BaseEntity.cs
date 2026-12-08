namespace MySetu.FormEngine.Domain.Common;

/// <summary>
/// Root of every persisted aggregate in the engine. Guid keys are used because
/// configuration rows are created by admins across environments and are exported /
/// imported between tenants; sequential integers would collide.
/// </summary>
public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
}
