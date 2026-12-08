using System.ComponentModel.DataAnnotations;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Enums;

namespace MySetu.FormEngine.Application.Submissions.Dtos;

// ---------------------------------------------------------------------------
// READ
// ---------------------------------------------------------------------------

/// <summary>
/// One line in a submissions list. Deliberately without the answers: an inbox of
/// two hundred incident reports should not drag two hundred jsonb documents across
/// the wire so the screen can show a date and a status.
/// </summary>
public sealed class SubmissionListItemDto
{
    public Guid Id { get; set; }
    public string ReferenceNumber { get; set; } = string.Empty;

    public Guid FormId { get; set; }
    public string FormCode { get; set; } = string.Empty;
    public string FormName { get; set; } = string.Empty;

    public Guid ModuleId { get; set; }
    public string ModuleCode { get; set; } = string.Empty;
    public string ModuleName { get; set; } = string.Empty;

    public SubmissionStatus Status { get; set; }

    /// <summary>
    /// A one-line description taken from the submission's own answers — the first
    /// text field that has one.
    ///
    /// Derived rather than configured, because asking an admin to nominate a title
    /// field on every form is a setting they will forget, and a list of
    /// "INCIDENT_REPORT-2026-000042" repeated forty times is unusable.
    /// </summary>
    public string? Title { get; set; }

    public Guid SubmittedBy { get; set; }
    public string SubmittedByName { get; set; } = string.Empty;
    public DateTimeOffset? SubmittedAtUtc { get; set; }

    public int AttachmentCount { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }

    /// <summary>Computed server-side from the lifecycle rules. The client obeys, never derives.</summary>
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
}

/// <summary>
/// A whole submission: the definition to render it with, the answers, what the
/// server calculated, its files and its history.
///
/// The definition travels WITH the submission rather than being fetched separately,
/// and for a submitted record it is the snapshot rather than the live form. That is
/// what makes a two-year-old incident report still render as the form that was
/// actually filled in.
/// </summary>
public sealed class SubmissionDetailDto
{
    public Guid Id { get; set; }
    public string ReferenceNumber { get; set; } = string.Empty;

    public SubmissionStatus Status { get; set; }

    public Guid FormId { get; set; }
    public Guid ModuleId { get; set; }

    public FormDefinitionContractDto Definition { get; set; } = new();

    /// <summary>
    /// True when <see cref="Definition"/> came from a snapshot taken at submit time
    /// and the live form has since changed. Shown in the UI as a quiet note, because
    /// "why does this look different from the form I opened today" deserves an answer.
    /// </summary>
    public bool IsHistoricStructure { get; set; }

    public Dictionary<string, object?> Answers { get; set; } = [];

    /// <summary>Calculated values as the SERVER worked them out, keyed by field name.</summary>
    public Dictionary<string, string?> Calculated { get; set; } = [];

    /// <summary>Section codes the rules hid when this was saved. The viewer hides them too.</summary>
    public List<string> HiddenSections { get; set; } = [];

    public Guid SubmittedBy { get; set; }
    public string SubmittedByName { get; set; } = string.Empty;
    public DateTimeOffset? SubmittedAtUtc { get; set; }
    public string? Comment { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }

    public List<SubmissionAttachmentDto> Attachments { get; set; } = [];
    public List<SubmissionEventDto> History { get; set; } = [];

    /// <summary>
    /// Phase 8: the approval route this submission is on, every round of it.
    ///
    /// Travels WITH the submission rather than being fetched separately, for the
    /// same reason the definition does: the viewer needs the record and its route
    /// together, and two requests to draw one page is two chances to show a state
    /// that never existed.
    ///
    /// Empty when the form has no published workflow, which is the normal case for
    /// most forms.
    /// </summary>
    public List<Workflow.Dtos.ApprovalTaskDto> Approvals { get; set; } = [];

    public bool CanEdit { get; set; }
    public bool CanSubmit { get; set; }
    public bool CanReopen { get; set; }
    public bool CanCancel { get; set; }
    public bool CanDelete { get; set; }
    public bool CanChangeAttachments { get; set; }
}

public sealed class SubmissionAttachmentDto
{
    public Guid Id { get; set; }
    public string? FieldName { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string UploadedByName { get; set; } = string.Empty;
}

public sealed class SubmissionEventDto
{
    public Guid Id { get; set; }
    public SubmissionEventType EventType { get; set; }
    public SubmissionStatus? FromStatus { get; set; }
    public SubmissionStatus? ToStatus { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string? Detail { get; set; }
}

// ---------------------------------------------------------------------------
// WRITE
// ---------------------------------------------------------------------------

/// <summary>
/// Creating a draft. The form is named by id; everything else about which module it
/// belongs to and which structure applies is read server-side.
/// </summary>
public sealed class CreateSubmissionRequest
{
    [Required]
    public Guid FormId { get; set; }

    /// <summary>Answers so far. An empty draft is perfectly legal.</summary>
    public Dictionary<string, object?> Answers { get; set; } = [];

    [MaxLength(2000)]
    public string? Comment { get; set; }

    /// <summary>
    /// Save and hand in at once. The ordinary case — most people fill a form and
    /// press Submit; the draft is a convenience, not a required step.
    /// </summary>
    public bool Submit { get; set; }
}

/// <summary>Replacing the answers on an existing draft.</summary>
public sealed class SaveSubmissionRequest
{
    public Dictionary<string, object?> Answers { get; set; } = [];

    [MaxLength(2000)]
    public string? Comment { get; set; }

    /// <summary>Hand it in with this save.</summary>
    public bool Submit { get; set; }
}

/// <summary>Reopening or cancelling. The reason goes on the history line.</summary>
public sealed class SubmissionReasonRequest
{
    [MaxLength(500)]
    public string? Reason { get; set; }
}

/// <summary>Filters for the submissions list. Every one of them is optional.</summary>
public sealed class SubmissionQuery
{
    public Guid? ModuleId { get; set; }
    public Guid? FormId { get; set; }

    [MaxLength(50)]
    public string? ModuleCode { get; set; }

    [MaxLength(50)]
    public string? FormCode { get; set; }

    public SubmissionStatus? Status { get; set; }

    /// <summary>
    /// True: only this user's own. False or absent: everything they are allowed to
    /// see, which for a user without submission.read.all is the same set — the
    /// server narrows it either way rather than trusting this flag.
    /// </summary>
    public bool? Mine { get; set; }

    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

// ---------------------------------------------------------------------------
// ATTACHMENTS
// ---------------------------------------------------------------------------

/// <summary>
/// One uploaded file on its way in, with the transport stripped off.
///
/// Deliberately not IFormFile: that type lives in ASP.NET Core, and Application
/// takes no framework dependencies. The controller opens the stream and passes
/// this.
/// </summary>
public sealed class AttachmentUpload
{
    public required Stream Content { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public long Length { get; init; }
    public string? FieldName { get; init; }
}

/// <summary>An attachment on its way out: what to send, and what to call it.</summary>
public sealed class AttachmentDownload
{
    public required Stream Content { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public long SizeBytes { get; init; }
}
