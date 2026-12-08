using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Submissions.Dtos;

namespace MySetu.FormEngine.Application.Submissions;

/// <summary>
/// Everything that can be done to a submission, for every form in the product.
///
/// One interface, not one per module. There is no IIncidentService, and adding a
/// sixth EHS module adds nothing here.
/// </summary>
public interface ISubmissionService
{
    Task<Result<PagedResult<SubmissionListItemDto>>> SearchAsync(
        PagedRequest paging,
        SubmissionQuery query,
        CancellationToken ct = default);

    Task<Result<SubmissionDetailDto>> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Starts a submission. With <c>Submit</c> set it is created and handed in as
    /// one operation, which is what the Submit button on a fresh form does.
    /// </summary>
    Task<Result<SubmissionDetailDto>> CreateAsync(
        CreateSubmissionRequest request,
        CancellationToken ct = default);

    /// <summary>Replaces the answers on a draft, optionally handing it in.</summary>
    Task<Result<SubmissionDetailDto>> SaveAsync(
        Guid id,
        SaveSubmissionRequest request,
        CancellationToken ct = default);

    /// <summary>Submitted back to Draft, so a mistake can be corrected in place.</summary>
    Task<Result<SubmissionDetailDto>> ReopenAsync(
        Guid id,
        SubmissionReasonRequest request,
        CancellationToken ct = default);

    /// <summary>Withdrawn. The row stays; "this was cancelled" is itself a fact.</summary>
    Task<Result<SubmissionDetailDto>> CancelAsync(
        Guid id,
        SubmissionReasonRequest request,
        CancellationToken ct = default);

    /// <summary>Only a draft, only by its author. Anything handed in is cancelled instead.</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken ct = default);

    Task<Result<SubmissionAttachmentDto>> AddAttachmentAsync(
        Guid submissionId,
        AttachmentUpload upload,
        CancellationToken ct = default);

    Task<Result<AttachmentDownload>> OpenAttachmentAsync(
        Guid submissionId,
        Guid attachmentId,
        CancellationToken ct = default);

    Task<Result> RemoveAttachmentAsync(
        Guid submissionId,
        Guid attachmentId,
        CancellationToken ct = default);
}

/// <summary>
/// Where attachment bytes live.
///
/// Local disk today. The interface exists so that the day a tenant needs Azure Blob
/// — and on a multi-tenant Azure deployment that day arrives — it is one class and
/// one registration, with no change to the service, the controller or the schema.
/// Storage keys are opaque strings for exactly that reason.
/// </summary>
public interface IFileStore
{
    /// <summary>
    /// Writes the content and returns the key it can be read back by, plus the
    /// SHA-256 of what was actually written.
    ///
    /// The hash is computed by the store rather than the caller because the store is
    /// the thing holding the bytes; anything else is a claim about them.
    /// </summary>
    Task<FileStoreResult> SaveAsync(Stream content, string contentType, CancellationToken ct = default);

    /// <summary>Null when the key is unknown — a missing file is not an exception.</summary>
    Task<Stream?> OpenAsync(string storageKey, CancellationToken ct = default);

    Task DeleteAsync(string storageKey, CancellationToken ct = default);
}

public sealed record FileStoreResult(string StorageKey, long SizeBytes, string ContentHash);

/// <summary>
/// What may be attached. Configuration rather than constants, because a plant that
/// wants CAD drawings on a permit should not need a release.
/// </summary>
public sealed class AttachmentOptions
{
    public const string SectionName = "Attachments";

    /// <summary>Where the local store writes. Relative paths resolve from the content root.</summary>
    public string RootPath { get; set; } = "App_Data/attachments";

    public int MaxSizeMegabytes { get; set; } = 25;

    public int MaxPerSubmission { get; set; } = 20;

    /// <summary>
    /// An allow-list, not a block-list. A block-list of dangerous types is a list
    /// you have to keep adding to forever, and the one you forgot is the one that
    /// matters.
    /// </summary>
    public List<string> AllowedContentTypes { get; set; } =
    [
        "image/jpeg",
        "image/png",
        "image/gif",
        "image/webp",
        "image/heic",
        "application/pdf",
        "text/plain",
        "text/csv",
        "application/msword",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "application/vnd.ms-excel",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "application/vnd.ms-powerpoint",
        "application/vnd.openxmlformats-officedocument.presentationml.presentation"
    ];

    public long MaxSizeBytes => (long)MaxSizeMegabytes * 1024 * 1024;
}
