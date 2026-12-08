using MySetu.FormEngine.Domain.Common;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Domain.Submissions;

/// <summary>
/// One filled-in form. An incident report, a work permit, a training record — all
/// of them, in this one table.
///
/// There is no incident_reports table and there never will be. The spec forbids a
/// physical table per business module, and it is right to: a new module would mean
/// a migration, a new entity, a new repository and a new controller, which is
/// exactly the hand-written code this engine exists to avoid.
///
/// The alternative to a table per module is usually a key/value table — one row per
/// answer. That is worse, not better: reading one submission becomes a join that
/// returns forty rows, and "incidents in Plant 1 last month" becomes a self-join per
/// field. So the answers live in ONE jsonb column, which is the one place in this
/// engine where jsonb earns its place:
///
///   * one row per submission, read and written in one operation;
///   * PostgreSQL can index and query inside it (GIN), so the reporting queries a
///     later phase needs are possible without a schema change;
///   * the shape is already defined — by the form definition — so nothing is lost
///     by not repeating it in DDL.
///
/// What jsonb does NOT do is validate. That is <c>SubmissionValidator</c>'s job, and
/// it runs before anything reaches this entity.
/// </summary>
public class FormSubmission : AuditableEntity
{
    /// <summary>
    /// Human-readable, unique, and safe to say out loud on the phone:
    /// <c>INCIDENT_REPORT-2026-000042</c>. Generated server-side; the client never
    /// proposes one.
    ///
    /// Null while it is a draft, and issued at the moment it is submitted. Numbering
    /// drafts instead would burn a number every time someone opened a form and
    /// wandered off, and an incident register with gaps in it is the kind of thing
    /// an auditor asks about for twenty minutes.
    /// </summary>
    public string? ReferenceNumber { get; set; }

    /// <summary>
    /// A one-line description taken from the answers, so a list of submissions reads
    /// as something other than forty identical reference numbers.
    ///
    /// Computed on every save from the first text field that has an answer, and
    /// stored. Deriving it at read time instead would mean loading and parsing every
    /// row's jsonb to draw one page of a list.
    /// </summary>
    public string? Title { get; set; }

    public Guid FormId { get; set; }

    /// <summary>
    /// Denormalised from the form. Worth the duplication: every submission list is
    /// filtered by module, and carrying it here turns that filter into an index hit
    /// instead of a join through forms.
    /// </summary>
    public Guid ModuleId { get; set; }

    /// <summary>
    /// The structure this submission was filled against.
    ///
    /// Null while it is a draft — a draft follows the live definition, because the
    /// person is filling it in right now. Set the moment it is submitted, and from
    /// then on it is what the submission is READ back through.
    ///
    /// Without this, an admin who reverts a published form to draft, renames a field
    /// and republishes would silently blank that answer on every submission already
    /// recorded. The answers would still be in the jsonb; nothing would know how to
    /// show them.
    /// </summary>
    public Guid? SnapshotId { get; set; }

    public SubmissionStatus Status { get; set; } = SubmissionStatus.Draft;

    /// <summary>
    /// The answers, keyed by field name. A table's answer is an array of row
    /// objects keyed by column field name — the one place the shape stops being
    /// flat, and it stops there.
    ///
    /// Held as a JSON string in the domain rather than a parsed object: the domain
    /// has no dependencies, and Infrastructure maps this straight into a jsonb
    /// column with no conversion. Application code works with the parsed dictionary
    /// and never reads this property directly.
    /// </summary>
    public string AnswersJson { get; set; } = "{}";

    /// <summary>
    /// The calculated fields as the SERVER worked them out at save time, keyed by
    /// field name.
    ///
    /// Stored separately from the answers so a total can never be mistaken for
    /// something a person typed. The client's values for these fields are thrown
    /// away on the way in — a browser can be told to send any number it likes, and
    /// a risk score that came from the browser is not a risk score.
    /// </summary>
    public string CalculatedJson { get; set; } = "{}";

    /// <summary>
    /// Who filled it in. Separate from <see cref="AuditableEntity.CreatedBy"/>
    /// because an admin acting on someone's behalf is a real case, and "who created
    /// the row" and "whose submission is it" are then different people.
    /// </summary>
    public Guid SubmittedBy { get; set; }

    /// <summary>Null until it is actually handed in.</summary>
    public DateTimeOffset? SubmittedAtUtc { get; set; }

    /// <summary>Free-text note the author adds when submitting. Optional.</summary>
    public string? Comment { get; set; }

    public ICollection<SubmissionAttachment> Attachments { get; set; } = [];

    public ICollection<SubmissionEvent> Events { get; set; } = [];
}

/// <summary>
/// A file hung off a submission — the photo of the damaged guard, the scan of the
/// signed permit.
///
/// The bytes are NOT in this table. They go to an <c>IFileStore</c>, which is local
/// disk today and Azure Blob the day a tenant needs it; the row holds only what is
/// needed to find them, show them in a list and refuse them if they are wrong.
/// </summary>
public class SubmissionAttachment : AuditableEntity
{
    public Guid SubmissionId { get; set; }

    /// <summary>
    /// Which field it belongs to, or null for a general attachment on the
    /// submission. A file-upload component type does not exist yet; this column is
    /// what lets one be added later without moving any data.
    /// </summary>
    public string? FieldName { get; set; }

    /// <summary>What the user called it. Shown, never used as a path.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// The key the store knows it by — a generated name, never the user's.
    ///
    /// A filename that arrives over HTTP is attacker-controlled: "../../appsettings.json"
    /// is a valid string. Generating our own removes the whole class of problem
    /// rather than trying to sanitise our way out of it.
    /// </summary>
    public string StorageKey { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    /// <summary>
    /// SHA-256 of the content, lower-case hex. Two uses: proving a file has not
    /// been altered since it was attached, and spotting the same photo uploaded
    /// four times.
    /// </summary>
    public string ContentHash { get; set; } = string.Empty;
}

/// <summary>
/// One line of a submission's history. Append-only: nothing updates or deletes a
/// row here, which is what makes it worth trusting.
/// </summary>
public class SubmissionEvent : BaseEntity
{
    public Guid SubmissionId { get; set; }

    public SubmissionEventType EventType { get; set; }

    /// <summary>Status before the event, where the event changed one.</summary>
    public SubmissionStatus? FromStatus { get; set; }

    /// <summary>Status after the event, where the event changed one.</summary>
    public SubmissionStatus? ToStatus { get; set; }

    public Guid? ActorId { get; set; }

    /// <summary>
    /// The actor's display name AS IT WAS. Denormalised on purpose — a history
    /// entry that renders "Deleted user" two years later has lost the thing it was
    /// written down for.
    /// </summary>
    public string ActorName { get; set; } = string.Empty;

    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>Whatever the event needs to say: a comment, a file name, a reason.</summary>
    public string? Detail { get; set; }
}
