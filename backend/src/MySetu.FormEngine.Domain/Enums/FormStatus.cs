namespace MySetu.FormEngine.Domain.Enums;

/// <summary>
/// Lifecycle of a form definition. The MVP has exactly two states — versioning is
/// explicitly out of scope, so there is no Archived/Superseded here.
///
/// Stored in PostgreSQL as text rather than an integer: configuration tables get
/// read by humans (and by DBAs during a tenant migration), and 'Published' is
/// obvious where '1' is not.
/// </summary>
public enum FormStatus
{
    /// <summary>Editable. Not offered to end users, and cannot receive submissions.</summary>
    Draft = 0,

    /// <summary>Visible to end users. Structural edits are refused while in this state.</summary>
    Published = 1
}
