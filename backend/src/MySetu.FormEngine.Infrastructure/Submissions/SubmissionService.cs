using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Application.Submissions;
using MySetu.FormEngine.Application.Submissions.Dtos;
using MySetu.FormEngine.Application.Workflow;
using MySetu.FormEngine.Application.Workflow.Dtos;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Domain.Submissions;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Submissions;

/// <summary>
/// Every submission in the product, for every form, through one service.
///
/// The rule this class exists to keep: nothing the client sends is trusted except
/// the answers to fields that were actually on screen. Status, reference number,
/// calculated values, who submitted it and when are all decided here. A request
/// body is a suggestion.
/// </summary>
public sealed class SubmissionService : ISubmissionService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly IFormStructureService _structures;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly IFileStore _files;
    private readonly IApprovalService _approvals;
    private readonly AttachmentOptions _attachments;

    public SubmissionService(
        AppDbContext db,
        IFormStructureService structures,
        ICurrentUser currentUser,
        IDateTimeProvider clock,
        IFileStore files,
        IApprovalService approvals,
        IOptions<AttachmentOptions> attachments)
    {
        _db = db;
        _structures = structures;
        _currentUser = currentUser;
        _clock = clock;
        _files = files;
        _approvals = approvals;
        _attachments = attachments.Value;
    }

    // ------------------------------------------------------------------- read

    public async Task<Result<PagedResult<SubmissionListItemDto>>> SearchAsync(
        PagedRequest paging,
        SubmissionQuery query,
        CancellationToken ct = default)
    {
        Guid viewer = _currentUser.RequireUserId();
        bool readAll = _currentUser.HasPermission(Permissions.SubmissionReadAll);

        IQueryable<FormSubmission> source = _db.FormSubmissions.AsNoTracking();

        // Narrowed here, on the server, from the validated token — not from the
        // Mine flag in the request. A user without read.all sees their own
        // submissions whatever they ask for.
        source = readAll
            ? source.Where(s => s.SubmittedBy == viewer || s.Status != SubmissionStatus.Draft)
            : source.Where(s => s.SubmittedBy == viewer);

        if (query.Mine == true)
        {
            source = source.Where(s => s.SubmittedBy == viewer);
        }

        if (query.ModuleId is Guid moduleId)
        {
            source = source.Where(s => s.ModuleId == moduleId);
        }

        if (query.FormId is Guid formId)
        {
            source = source.Where(s => s.FormId == formId);
        }

        if (query.Status is SubmissionStatus status)
        {
            source = source.Where(s => s.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.ModuleCode))
        {
            string code = CodeRules.Normalise(query.ModuleCode);
            source = source.Where(s => _db.Modules.Any(m => m.Id == s.ModuleId && m.Code == code));
        }

        if (!string.IsNullOrWhiteSpace(query.FormCode))
        {
            string code = CodeRules.Normalise(query.FormCode);
            source = source.Where(s => _db.FormDefinitions.Any(f => f.Id == s.FormId && f.Code == code));
        }

        if (query.From is DateOnly from)
        {
            DateTimeOffset start = new(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            source = source.Where(s => s.CreatedAtUtc >= start);
        }

        if (query.To is DateOnly to)
        {
            // Inclusive of the whole day the user picked. Comparing against the
            // start of the NEXT day avoids the classic bug where everything filed
            // after midnight on the end date silently disappears.
            DateTimeOffset end = new(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            source = source.Where(s => s.CreatedAtUtc < end);
        }

        if (!string.IsNullOrWhiteSpace(paging.Search))
        {
            // Phase 12A — lower-cased and matched with LIKE on lower(column): case-insensitive
            // on every database, where ILIKE was PostgreSQL only.
            string term = $"%{paging.Search.Trim().ToLowerInvariant()}%";
            source = source.Where(s =>
                (s.ReferenceNumber != null && EF.Functions.Like(s.ReferenceNumber.ToLower(), term)) ||
                (s.Title != null && EF.Functions.Like(s.Title.ToLower(), term)));
        }

        int total = await source.CountAsync(ct);

        // Projected in the database, joined to the names the list needs. The answers
        // column is deliberately not selected: a page of 25 submissions should not
        // drag 25 jsonb documents across to render a date and a status.
        var rows = await source
            .OrderByDescending(s => s.CreatedAtUtc)
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .Select(s => new
            {
                s.Id,
                s.ReferenceNumber,
                s.Title,
                s.FormId,
                s.ModuleId,
                s.Status,
                s.SubmittedBy,
                s.SubmittedAtUtc,
                s.CreatedAtUtc,
                s.ModifiedAtUtc,
                FormCode = _db.FormDefinitions.Where(f => f.Id == s.FormId).Select(f => f.Code).FirstOrDefault(),
                FormName = _db.FormDefinitions.Where(f => f.Id == s.FormId).Select(f => f.Name).FirstOrDefault(),
                ModuleCode = _db.Modules.Where(m => m.Id == s.ModuleId).Select(m => m.Code).FirstOrDefault(),
                ModuleName = _db.Modules.Where(m => m.Id == s.ModuleId).Select(m => m.Name).FirstOrDefault(),
                SubmittedByName = _db.Users.Where(u => u.Id == s.SubmittedBy).Select(u => u.FullName).FirstOrDefault(),
                AttachmentCount = _db.SubmissionAttachments.Count(a => a.SubmissionId == s.Id)
            })
            .ToListAsync(ct);

        List<SubmissionListItemDto> items = rows.Select(row => new SubmissionListItemDto
        {
            Id = row.Id,
            ReferenceNumber = row.ReferenceNumber ?? string.Empty,
            Title = row.Title,
            FormId = row.FormId,
            FormCode = row.FormCode ?? string.Empty,
            FormName = row.FormName ?? string.Empty,
            ModuleId = row.ModuleId,
            ModuleCode = row.ModuleCode ?? string.Empty,
            ModuleName = row.ModuleName ?? string.Empty,
            Status = row.Status,
            SubmittedBy = row.SubmittedBy,
            SubmittedByName = row.SubmittedByName ?? string.Empty,
            SubmittedAtUtc = row.SubmittedAtUtc,
            AttachmentCount = row.AttachmentCount,
            CreatedAtUtc = row.CreatedAtUtc,
            ModifiedAtUtc = row.ModifiedAtUtc,
            CanEdit = row.SubmittedBy == viewer && SubmissionLifecycleRules.CanEditAnswers(row.Status),
            CanDelete = row.SubmittedBy == viewer && SubmissionLifecycleRules.CanDelete(row.Status)
        }).ToList();

        return Result.Success(new PagedResult<SubmissionListItemDto>(
            items, total, paging.Page, paging.PageSize));
    }

    public async Task<Result<SubmissionDetailDto>> GetAsync(Guid id, CancellationToken ct = default)
    {
        Result<FormSubmission> loaded = await LoadForReadAsync(id, ct);

        return loaded.Failed
            ? Result<SubmissionDetailDto>.Failure(loaded.Error!)
            : Result.Success(await BuildDetailAsync(loaded.Value!, ct));
    }

    // ------------------------------------------------------------------ write

    public async Task<Result<SubmissionDetailDto>> CreateAsync(
        CreateSubmissionRequest request,
        CancellationToken ct = default)
    {
        Guid actor = _currentUser.RequireUserId();

        FormDefinition? form = await _db.FormDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == request.FormId, ct);

        if (form is null)
        {
            return Result<SubmissionDetailDto>.Failure(
                new AppError("not_found", "That form was not found.", ErrorKind.NotFound));
        }

        if (!FormLifecycleRules.CanAcceptSubmissions(form.Status, form.IsActive))
        {
            return Result<SubmissionDetailDto>.Failure(new AppError(
                "form_not_published",
                $"'{form.Name}' is not published, so it cannot accept submissions yet.",
                ErrorKind.Conflict));
        }

        Result<FormDefinitionContractDto> contract = await _structures.GetContractAsync(form.Id, ct);

        if (contract.Failed)
        {
            return Result<SubmissionDetailDto>.Failure(contract.Error!);
        }

        SubmissionStatus target = request.Submit ? SubmissionStatus.Submitted : SubmissionStatus.Draft;

        SubmissionValidator.Outcome outcome =
            SubmissionValidator.Validate(contract.Value!, request.Answers, target);

        if (!outcome.IsValid)
        {
            return Result<SubmissionDetailDto>.Failure(ValidationError(outcome));
        }

        // Phase 10 — people chosen in User fields must exist, be active and hold the
        // field's role. The validator cannot see the users table; this can.
        if (await CheckPeopleAsync(contract.Value!, outcome.Answers, ct) is AppError peopleError)
        {
            return Result<SubmissionDetailDto>.Failure(peopleError);
        }

        FormSubmission submission = new()
        {
            FormId = form.Id,
            ModuleId = form.ModuleId,
            Status = SubmissionStatus.Draft,
            SubmittedBy = actor,
            Comment = Trim(request.Comment),
            AnswersJson = JsonSerializer.Serialize(outcome.Answers, Json),
            CalculatedJson = JsonSerializer.Serialize(outcome.Calculated, Json),
            Title = DeriveTitle(contract.Value!, outcome.Answers)
        };

        string actorName = await ActorNameAsync(actor, ct);

        await InTransactionAsync(async () =>
        {
            _db.FormSubmissions.Add(submission);

            AddEvent(submission, SubmissionEventType.Created, null, SubmissionStatus.Draft,
                actor, actorName, null);

            if (request.Submit)
            {
                await HandInAsync(submission, form, contract.Value!, actor, actorName,
                    Trim(request.Comment), outcome.Answers, outcome.Calculated, ct);
            }

            await _db.SaveChangesAsync(ct);
        }, ct);

        return Result.Success(await BuildDetailAsync(submission, ct));
    }

    public async Task<Result<SubmissionDetailDto>> SaveAsync(
        Guid id,
        SaveSubmissionRequest request,
        CancellationToken ct = default)
    {
        Guid actor = _currentUser.RequireUserId();

        FormSubmission? submission = await _db.FormSubmissions
            .Include(s => s.Attachments)
            .FirstOrDefaultAsync(s => s.Id == id, ct);

        if (submission is null)
        {
            return NotFound();
        }

        // Editing is the author's alone. read.all lets a manager SEE a submission;
        // it has never meant writing in somebody else's incident report.
        if (submission.SubmittedBy != actor)
        {
            return Result<SubmissionDetailDto>.Failure(new AppError(
                "forbidden", "Only the person who started this submission can change it.",
                ErrorKind.Forbidden));
        }

        if (!SubmissionLifecycleRules.CanEditAnswers(submission.Status))
        {
            return Result<SubmissionDetailDto>.Failure(new AppError(
                "not_editable",
                $"This submission is {submission.Status} and cannot be edited. Reopen it first.",
                ErrorKind.Conflict));
        }

        FormDefinition? form = await _db.FormDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == submission.FormId, ct);

        if (form is null)
        {
            return NotFound();
        }

        if (request.Submit && !FormLifecycleRules.CanAcceptSubmissions(form.Status, form.IsActive))
        {
            return Result<SubmissionDetailDto>.Failure(new AppError(
                "form_not_published",
                $"'{form.Name}' is not published, so it cannot accept submissions.",
                ErrorKind.Conflict));
        }

        // A draft follows the LIVE definition: the person is filling it in now, and
        // showing them last week's structure would be actively unhelpful.
        Result<FormDefinitionContractDto> contract = await _structures.GetContractAsync(form.Id, ct);

        if (contract.Failed)
        {
            return Result<SubmissionDetailDto>.Failure(contract.Error!);
        }

        SubmissionStatus target = request.Submit ? SubmissionStatus.Submitted : SubmissionStatus.Draft;

        if (request.Submit)
        {
            string? failure = SubmissionLifecycleRules
                .DescribeTransitionFailure(submission.Status, SubmissionStatus.Submitted);

            if (failure is not null)
            {
                return Result<SubmissionDetailDto>.Failure(
                    new AppError("invalid_transition", failure, ErrorKind.Conflict));
            }
        }

        SubmissionValidator.Outcome outcome =
            SubmissionValidator.Validate(contract.Value!, request.Answers, target);

        if (!outcome.IsValid)
        {
            return Result<SubmissionDetailDto>.Failure(ValidationError(outcome));
        }

        // Phase 10 — people chosen in User fields must exist, be active and hold the
        // field's role. The validator cannot see the users table; this can.
        if (await CheckPeopleAsync(contract.Value!, outcome.Answers, ct) is AppError peopleError)
        {
            return Result<SubmissionDetailDto>.Failure(peopleError);
        }

        submission.AnswersJson = JsonSerializer.Serialize(outcome.Answers, Json);
        submission.CalculatedJson = JsonSerializer.Serialize(outcome.Calculated, Json);
        submission.Title = DeriveTitle(contract.Value!, outcome.Answers);
        submission.Comment = Trim(request.Comment) ?? submission.Comment;

        string actorName = await ActorNameAsync(actor, ct);

        await InTransactionAsync(async () =>
        {
            if (request.Submit)
            {
                await HandInAsync(submission, form, contract.Value!, actor, actorName,
                    Trim(request.Comment), outcome.Answers, outcome.Calculated, ct);
            }
            else
            {
                AddEvent(submission, SubmissionEventType.DraftSaved, null, null, actor, actorName, null);
            }

            await _db.SaveChangesAsync(ct);
        }, ct);

        return Result.Success(await BuildDetailAsync(submission, ct));
    }

    public async Task<Result<SubmissionDetailDto>> ReopenAsync(
        Guid id,
        SubmissionReasonRequest request,
        CancellationToken ct = default)
        => await TransitionAsync(
            id,
            SubmissionStatus.Draft,
            SubmissionEventType.Reopened,
            request.Reason,
            ct);

    public async Task<Result<SubmissionDetailDto>> CancelAsync(
        Guid id,
        SubmissionReasonRequest request,
        CancellationToken ct = default)
        => await TransitionAsync(
            id,
            SubmissionStatus.Cancelled,
            SubmissionEventType.Cancelled,
            request.Reason,
            ct);

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        Guid actor = _currentUser.RequireUserId();

        FormSubmission? submission = await _db.FormSubmissions
            .FirstOrDefaultAsync(s => s.Id == id, ct);

        if (submission is null)
        {
            return Result.Failure(new AppError("not_found", "That submission was not found.", ErrorKind.NotFound));
        }

        if (submission.SubmittedBy != actor)
        {
            return Result.Failure(new AppError(
                "forbidden", "Only the person who started this submission can delete it.",
                ErrorKind.Forbidden));
        }

        if (!SubmissionLifecycleRules.CanDelete(submission.Status))
        {
            return Result.Failure(new AppError(
                "not_deletable",
                "Only a draft can be deleted. Cancel this submission instead — the record is kept.",
                ErrorKind.Conflict));
        }

        // Soft delete, like every other row in the engine. The interceptor stamps
        // who and when; the global query filter takes it out of every read.
        submission.IsDeleted = true;

        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    // ------------------------------------------------------------ attachments

    public async Task<Result<SubmissionAttachmentDto>> AddAttachmentAsync(
        Guid submissionId,
        AttachmentUpload upload,
        CancellationToken ct = default)
    {
        Guid actor = _currentUser.RequireUserId();

        FormSubmission? submission = await _db.FormSubmissions
            .Include(s => s.Attachments)
            .FirstOrDefaultAsync(s => s.Id == submissionId, ct);

        if (submission is null)
        {
            return Result<SubmissionAttachmentDto>.Failure(
                new AppError("not_found", "That submission was not found.", ErrorKind.NotFound));
        }

        if (submission.SubmittedBy != actor)
        {
            return Result<SubmissionAttachmentDto>.Failure(new AppError(
                "forbidden", "Only the person who started this submission can attach files.",
                ErrorKind.Forbidden));
        }

        if (!SubmissionLifecycleRules.CanChangeAttachments(submission.Status))
        {
            return Result<SubmissionAttachmentDto>.Failure(new AppError(
                "not_editable",
                $"This submission is {submission.Status}. Reopen it to change its files.",
                ErrorKind.Conflict));
        }

        if (submission.Attachments.Count >= _attachments.MaxPerSubmission)
        {
            return Result<SubmissionAttachmentDto>.Failure(new AppError(
                "too_many_files",
                $"A submission can carry at most {_attachments.MaxPerSubmission} files.",
                ErrorKind.Validation));
        }

        string contentType = (upload.ContentType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();

        if (!_attachments.AllowedContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
        {
            return Result<SubmissionAttachmentDto>.Failure(new AppError(
                "file_type_not_allowed",
                $"'{contentType}' files cannot be attached. Allowed: images, PDF, Office documents and plain text.",
                ErrorKind.Validation));
        }

        // Checked before writing, from the declared length, AND after writing from
        // what actually landed. The declared length is a header and a header is a
        // claim.
        if (upload.Length > _attachments.MaxSizeBytes)
        {
            return Result<SubmissionAttachmentDto>.Failure(TooLarge());
        }

        FileStoreResult stored = await _files.SaveAsync(upload.Content, contentType, ct);

        if (stored.SizeBytes > _attachments.MaxSizeBytes)
        {
            await _files.DeleteAsync(stored.StorageKey, ct);
            return Result<SubmissionAttachmentDto>.Failure(TooLarge());
        }

        SubmissionAttachment attachment = new()
        {
            SubmissionId = submission.Id,
            FieldName = Trim(upload.FieldName),
            FileName = SafeFileName(upload.FileName),
            StorageKey = stored.StorageKey,
            ContentType = contentType,
            SizeBytes = stored.SizeBytes,
            ContentHash = stored.ContentHash
        };

        _db.SubmissionAttachments.Add(attachment);

        AddEvent(submission, SubmissionEventType.AttachmentAdded, null, null,
            actor, await ActorNameAsync(actor, ct), attachment.FileName);

        await _db.SaveChangesAsync(ct);

        return Result.Success(new SubmissionAttachmentDto
        {
            Id = attachment.Id,
            FieldName = attachment.FieldName,
            FileName = attachment.FileName,
            ContentType = attachment.ContentType,
            SizeBytes = attachment.SizeBytes,
            ContentHash = attachment.ContentHash,
            CreatedAtUtc = _clock.UtcNow,
            UploadedByName = await ActorNameAsync(actor, ct)
        });
    }

    public async Task<Result<AttachmentDownload>> OpenAttachmentAsync(
        Guid submissionId,
        Guid attachmentId,
        CancellationToken ct = default)
    {
        // Read permission on the SUBMISSION, checked first. Attachment ids are
        // guessable in the way any id is; the gate is the parent record, not the
        // obscurity of the key.
        Result<FormSubmission> loaded = await LoadForReadAsync(submissionId, ct);

        if (loaded.Failed)
        {
            return Result<AttachmentDownload>.Failure(loaded.Error!);
        }

        SubmissionAttachment? attachment = await _db.SubmissionAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.SubmissionId == submissionId, ct);

        if (attachment is null)
        {
            return Result<AttachmentDownload>.Failure(
                new AppError("not_found", "That file was not found.", ErrorKind.NotFound));
        }

        Stream? content = await _files.OpenAsync(attachment.StorageKey, ct);

        if (content is null)
        {
            return Result<AttachmentDownload>.Failure(new AppError(
                "file_missing",
                "That file is recorded against this submission but is missing from storage.",
                ErrorKind.NotFound));
        }

        return Result.Success(new AttachmentDownload
        {
            Content = content,
            FileName = attachment.FileName,
            ContentType = attachment.ContentType,
            SizeBytes = attachment.SizeBytes
        });
    }

    public async Task<Result> RemoveAttachmentAsync(
        Guid submissionId,
        Guid attachmentId,
        CancellationToken ct = default)
    {
        Guid actor = _currentUser.RequireUserId();

        FormSubmission? submission = await _db.FormSubmissions
            .FirstOrDefaultAsync(s => s.Id == submissionId, ct);

        if (submission is null)
        {
            return Result.Failure(new AppError("not_found", "That submission was not found.", ErrorKind.NotFound));
        }

        if (submission.SubmittedBy != actor)
        {
            return Result.Failure(new AppError(
                "forbidden", "Only the person who started this submission can remove its files.",
                ErrorKind.Forbidden));
        }

        if (!SubmissionLifecycleRules.CanChangeAttachments(submission.Status))
        {
            return Result.Failure(new AppError(
                "not_editable",
                $"This submission is {submission.Status}. Reopen it to change its files.",
                ErrorKind.Conflict));
        }

        SubmissionAttachment? attachment = await _db.SubmissionAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.SubmissionId == submissionId, ct);

        if (attachment is null)
        {
            return Result.Failure(new AppError("not_found", "That file was not found.", ErrorKind.NotFound));
        }

        // The row goes; the bytes stay. Deleting the file here and failing to save
        // the row afterwards would leave a submission pointing at nothing, which is
        // worse than an orphaned blob. A sweep can find orphans later using the
        // unique index on storage_key; nothing can recover a file deleted in error.
        attachment.IsDeleted = true;

        AddEvent(submission, SubmissionEventType.AttachmentRemoved, null, null,
            actor, await ActorNameAsync(actor, ct), attachment.FileName);

        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    // ------------------------------------------------------------- transition

    private async Task<Result<SubmissionDetailDto>> TransitionAsync(
        Guid id,
        SubmissionStatus to,
        SubmissionEventType eventType,
        string? reason,
        CancellationToken ct)
    {
        Guid actor = _currentUser.RequireUserId();

        FormSubmission? submission = await _db.FormSubmissions
            .FirstOrDefaultAsync(s => s.Id == id, ct);

        if (submission is null)
        {
            return NotFound();
        }

        // The author may always reopen or cancel their own. Anyone holding
        // submission.approve may too, because that is the person who has to deal
        // with a report filed against the wrong shift at 3am.
        bool allowed = submission.SubmittedBy == actor
            || _currentUser.HasPermission(Permissions.SubmissionApprove);

        if (!allowed)
        {
            return Result<SubmissionDetailDto>.Failure(new AppError(
                "forbidden", "You cannot change the status of this submission.", ErrorKind.Forbidden));
        }

        string? failure = SubmissionLifecycleRules.DescribeTransitionFailure(submission.Status, to);

        if (failure is not null)
        {
            return Result<SubmissionDetailDto>.Failure(
                new AppError("invalid_transition", failure, ErrorKind.Conflict));
        }

        SubmissionStatus from = submission.Status;
        submission.Status = to;

        // An abandoned submission must not leave tasks sitting in somebody's inbox
        // for ever. Reopening does the same, because the route restarts from step
        // one when it is handed in again.
        if (to is SubmissionStatus.Cancelled or SubmissionStatus.Draft)
        {
            await _approvals.CancelOutstandingAsync(
                submission.Id,
                to == SubmissionStatus.Cancelled
                    ? "The submission was cancelled."
                    : "The submission was reopened by its author.",
                ct);
        }

        AddEvent(submission, eventType, from, to, actor, await ActorNameAsync(actor, ct), Trim(reason));

        await _db.SaveChangesAsync(ct);

        return Result.Success(await BuildDetailAsync(submission, ct));
    }

    /// <summary>
    /// Everything that turns a draft into a record: a reference number, a frozen
    /// copy of the structure, a timestamp and a history line.
    ///
    /// Called inside the caller's transaction, and it does NOT save — the caller
    /// does, once, so the number and the row commit together or not at all.
    /// </summary>
    private async Task HandInAsync(
        FormSubmission submission,
        FormDefinition form,
        FormDefinitionContractDto contract,
        Guid actor,
        string actorName,
        string? comment,
        IReadOnlyDictionary<string, object?> outcomeAnswers,
        IReadOnlyDictionary<string, string?> outcomeCalculated,
        CancellationToken ct)
    {
        SubmissionStatus from = submission.Status;

        submission.Status = SubmissionStatus.Submitted;
        submission.SubmittedAtUtc = _clock.UtcNow;
        submission.SnapshotId = await ResolveSnapshotAsync(form, contract, ct);

        // Re-submitting a reopened record keeps its original number. An incident
        // that was corrected is the same incident.
        submission.ReferenceNumber ??= SubmissionLifecycleRules.FormatReference(
            form.Code,
            _clock.UtcNow.Year,
            await NextSequenceAsync(form.Id, _clock.UtcNow.Year, ct));

        AddEvent(submission, SubmissionEventType.Submitted, from, SubmissionStatus.Submitted,
            actor, actorName, comment);

        // Phase 8. The route decides what happens next, and it answers null when
        // there is nothing to do — no published workflow, or every step conditional
        // and no condition held. In that case the submission parks at Submitted,
        // exactly as it did in Phase 7, which is why adding approval changed nothing
        // about forms that were already working.
        SubmissionStatus? routed = await _approvals.StartAsync(
            submission, contract, outcomeAnswers, outcomeCalculated, ct);

        if (routed is SubmissionStatus next)
        {
            submission.Status = next;

            AddEvent(submission, SubmissionEventType.SentForApproval,
                SubmissionStatus.Submitted, next, actor, actorName, null);
        }
    }

    /// <summary>
    /// Finds or creates the snapshot row for this exact structure.
    ///
    /// The status flags are normalised before hashing and storing: a form being
    /// unpublished and republished does not change its structure, and letting a
    /// flag into the hash would mint a new snapshot on every publish cycle.
    /// </summary>
    private async Task<Guid> ResolveSnapshotAsync(
        FormDefinition form,
        FormDefinitionContractDto contract,
        CancellationToken ct)
    {
        FormDefinitionContractDto frozen = contract;

        frozen.Status = FormStatus.Published;
        frozen.CanEditStructure = false;
        frozen.CanAcceptSubmissions = true;

        string json = JsonSerializer.Serialize(frozen, Json);
        string hash = Sha256(json);

        Guid? existing = await _db.FormSnapshots
            .AsNoTracking()
            .Where(s => s.FormId == form.Id && s.StructureHash == hash)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);

        if (existing is Guid found)
        {
            return found;
        }

        FormSnapshot snapshot = new()
        {
            FormId = form.Id,
            StructureHash = hash,
            ContractJson = json,
            FormCode = form.Code,
            FormName = form.Name
        };

        _db.FormSnapshots.Add(snapshot);

        return snapshot.Id;
    }

    /// <summary>
    /// The next number for this form's CODE and year, allocated atomically.
    ///
    /// Phase 9 fix. References read FORMCODE-YEAR-NNNNNN and are unique across the
    /// whole table, but a form code is only unique within its module — two modules
    /// may both have a "MONTHLY". Counting per form therefore gave both of them
    /// MONTHLY-2026-000001, and the second submission failed on the unique index.
    /// Numbers are now counted per code: every form sharing a code draws from one
    /// sequence, kept on the row of the oldest such form, and a number already
    /// issued under the old per-form counting is never handed out again.
    ///
    /// One statement. PostgreSQL serialises the conflicting writers on the row, so
    /// two operators pressing Submit in the same second get 42 and 43 rather than
    /// both getting 42 and one of them losing to the unique index.
    ///
    /// Raw SQL rather than read-modify-write through the change tracker, because
    /// EF cannot express INSERT ... ON CONFLICT ... RETURNING, and the read-modify-
    /// write version is exactly the race this is here to avoid.
    ///
    /// And raw ADO rather than SqlQueryRaw, which is the part worth explaining.
    /// This statement is NOT a query: EF calls it "non-composable", meaning it
    /// cannot be wrapped in a subquery. The moment anything composes over it — and
    /// FirstAsync composes a LIMIT 1 — EF refuses at runtime with:
    ///
    ///   'FromSql' or 'SqlQuery' was called with non-composable SQL and with a
    ///   query composing over it.
    ///
    /// Going straight to the connection removes the question entirely: the text
    /// below is exactly what reaches PostgreSQL. A statement that is not a query
    /// should not be routed through the query layer.
    /// </summary>
    private async Task<int> NextSequenceAsync(Guid formId, int year, CancellationToken ct)
    {
        const string sql = """
            WITH me AS (
                SELECT code FROM form_definitions WHERE id = @formId
            ),
            canonical AS (
                SELECT f.id
                  FROM form_definitions f, me
                 WHERE f.code = me.code
                 ORDER BY f.created_at_utc, f.id
                 LIMIT 1
            ),
            peers AS (
                SELECT COALESCE(MAX(c.last_value), 0) AS top
                  FROM submission_counters c
                  JOIN form_definitions f ON f.id = c.form_id, me
                 WHERE f.code = me.code AND c."year" = @year
            )
            INSERT INTO submission_counters (form_id, "year", last_value)
            SELECT canonical.id, @year, peers.top + 1 FROM canonical, peers
            ON CONFLICT (form_id, "year")
            DO UPDATE SET last_value = GREATEST(submission_counters.last_value, (SELECT top FROM peers)) + 1
            RETURNING last_value
            """;

        // Phase 12A — the same allocation written for SQL Server when that is the database.
        bool sqlServer = _db.Database.IsSqlServer();

        // Phase 12D — and in PL/SQL when it is Oracle (OracleSequence).
        bool oracle = DatabaseProviders.IsOracle(_db.Database.ProviderName);

        DbConnection connection = _db.Database.GetDbConnection();

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        await using DbCommand command = connection.CreateCommand();

        command.CommandText = sqlServer ? SqlServerNextSequenceSql : sql;

        // Enlisted by hand. A command created straight off the connection does not
        // join EF's transaction on its own, and the counter and the submission must
        // commit together — otherwise a rolled-back submit still burns a number.
        command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();

        if (oracle)
        {
            RelationalTypeMapping guidMapping = _db.GetService<IRelationalTypeMappingSource>().FindMapping(typeof(Guid))
                ?? throw new InvalidOperationException("Oracle's EF Core provider has no mapping for Guid.");

            return await OracleSequence.ExecuteAsync(command, guidMapping, formId, year, ct)
                ?? throw new InvalidOperationException(
                    $"The reference counter for form {formId} returned nothing for {year}.");
        }

        // SqlClient matches parameters by their full name, '@' included.
        string prefix = sqlServer ? "@" : string.Empty;

        command.Parameters.Add(Parameter(command, prefix + "formId", formId));
        command.Parameters.Add(Parameter(command, prefix + "year", year));

        object? allocated = await command.ExecuteScalarAsync(ct);

        if (allocated is null || allocated == DBNull.Value)
        {
            // Cannot happen: the statement always returns exactly one row. Said out
            // loud anyway, because the alternative is a submission with reference
            // number 0 and no idea why.
            throw new InvalidOperationException(
                $"The reference counter for form {formId} returned nothing for {year}.");
        }

        return Convert.ToInt32(allocated, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Phase 12A — <see cref="NextSequenceAsync"/>'s statement in T-SQL, row for row
    /// the same result. SQL Server has no ON CONFLICT, so it is the standard safe
    /// upsert: the peers' highest number is read under UPDLOCK + HOLDLOCK, which holds
    /// the lock until the caller's transaction ends, so a second Submit for the same
    /// code waits here rather than reading the same number; then the canonical row is
    /// updated, or inserted when it does not exist yet. A form that does not exist
    /// returns NULL, which the caller reports exactly as it does on PostgreSQL.
    /// </summary>
    private const string SqlServerNextSequenceSql = """
        SET NOCOUNT ON;
        DECLARE @code nvarchar(100), @canonical uniqueidentifier, @top int, @next int;

        SELECT @code = code FROM form_definitions WHERE id = @formId;

        SELECT TOP (1) @canonical = id
          FROM form_definitions
         WHERE code = @code
         ORDER BY created_at_utc, id;

        IF @canonical IS NULL
        BEGIN
            SELECT CAST(NULL AS int);
            RETURN;
        END

        SELECT @top = COALESCE(MAX(c.last_value), 0)
          FROM submission_counters c WITH (UPDLOCK, HOLDLOCK)
          JOIN form_definitions f ON f.id = c.form_id
         WHERE f.code = @code AND c.[year] = @year;

        UPDATE submission_counters
           SET @next = last_value = CASE WHEN last_value > @top THEN last_value ELSE @top END + 1
         WHERE form_id = @canonical AND [year] = @year;

        IF @@ROWCOUNT = 0
        BEGIN
            SET @next = @top + 1;

            INSERT INTO submission_counters (form_id, [year], last_value)
            VALUES (@canonical, @year, @next);
        END

        SELECT @next;
        """;

    private static DbParameter Parameter(DbCommand command, string name, object value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        return parameter;
    }

    // --------------------------------------------------------------- building

    private async Task<Result<FormSubmission>> LoadForReadAsync(Guid id, CancellationToken ct)
    {
        Guid viewer = _currentUser.RequireUserId();

        FormSubmission? submission = await _db.FormSubmissions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id, ct);

        if (submission is null)
        {
            return Result<FormSubmission>.Failure(
                new AppError("not_found", "That submission was not found.", ErrorKind.NotFound));
        }

        bool visible = SubmissionLifecycleRules.IsVisibleTo(
            submission.Status,
            submission.SubmittedBy,
            viewer,
            _currentUser.HasPermission(Permissions.SubmissionReadAll));

        // Phase 8 — somebody asked to approve a submission can read it, whether or
        // not they hold read.all. The inbox lists it for them; the record must not
        // then answer "not found". A role made for one job — a plant head who signs
        // off serious incidents — should not need licence to read the whole
        // register to do it.
        if (!visible && submission.Status != SubmissionStatus.Draft)
        {
            visible = await _approvals.IsCallerOnRouteAsync(submission.Id, ct);
        }

        // "Not found" rather than "forbidden", on purpose. Telling someone that a
        // submission they cannot see exists is itself a small leak, and on an
        // incident register it is not always a small one.
        return visible
            ? Result.Success(submission)
            : Result<FormSubmission>.Failure(
                new AppError("not_found", "That submission was not found.", ErrorKind.NotFound));
    }

    private async Task<SubmissionDetailDto> BuildDetailAsync(FormSubmission submission, CancellationToken ct)
    {
        Guid viewer = _currentUser.UserId ?? Guid.Empty;
        bool isOwner = submission.SubmittedBy == viewer;
        bool canApprove = _currentUser.HasPermission(Permissions.SubmissionApprove);

        FormDefinitionContractDto definition;
        bool historic = false;

        if (submission.SnapshotId is Guid snapshotId)
        {
            FormSnapshot? snapshot = await _db.FormSnapshots
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == snapshotId, ct);

            if (snapshot is not null)
            {
                definition = JsonSerializer.Deserialize<FormDefinitionContractDto>(
                    snapshot.ContractJson, Json) ?? new FormDefinitionContractDto();

                // A cheap, honest signal: a newer snapshot for the same form only
                // exists once somebody has filed against a different structure. It
                // will not flag a change that nobody has submitted under yet, which
                // is the safe direction to be wrong in — the record still renders
                // through its own snapshot either way.
                Guid newest = await _db.FormSnapshots
                    .AsNoTracking()
                    .Where(s => s.FormId == submission.FormId)
                    .OrderByDescending(s => s.CreatedAtUtc)
                    .Select(s => s.Id)
                    .FirstOrDefaultAsync(ct);

                historic = newest != Guid.Empty && newest != snapshotId;
            }
            else
            {
                definition = await LiveDefinitionAsync(submission.FormId, ct);
            }
        }
        else
        {
            definition = await LiveDefinitionAsync(submission.FormId, ct);
        }

        Dictionary<string, object?> answers =
            JsonSerializer.Deserialize<Dictionary<string, object?>>(submission.AnswersJson, Json) ?? [];

        Dictionary<string, string?> calculated =
            JsonSerializer.Deserialize<Dictionary<string, string?>>(submission.CalculatedJson, Json) ?? [];

        // Queried rather than read off the navigation properties. The entity reaches
        // this method by several routes — freshly created, loaded for a save, loaded
        // for a read — and only one of them has the collections populated. Relying
        // on the navigation gave a detail page that showed one history line after a
        // save and the full list after a refresh, which is the sort of bug that
        // survives a demo and gets found in production.
        List<SubmissionAttachment> attachments = await _db.SubmissionAttachments
            .AsNoTracking()
            .Where(a => a.SubmissionId == submission.Id)
            .OrderBy(a => a.CreatedAtUtc)
            .ToListAsync(ct);

        List<SubmissionEvent> history = await _db.SubmissionEvents
            .AsNoTracking()
            .Where(e => e.SubmissionId == submission.Id)
            .OrderBy(e => e.OccurredAtUtc)
            .ToListAsync(ct);

        // Re-run over the stored answers so the viewer hides exactly what was hidden
        // when this was filed. Recomputed rather than stored: it is a pure function
        // of the definition and the answers, and both of those are right here.
        EvaluateResponseDto evaluation = FormEvaluator.Evaluate(definition, answers);

        Result<IReadOnlyList<ApprovalTaskDto>> approvalResult =
            await _approvals.GetForSubmissionAsync(submission.Id, ct);

        List<ApprovalTaskDto> approvals = approvalResult.Succeeded
            ? approvalResult.Value!.ToList()
            : [];

        Dictionary<Guid, string> names = await NamesForAsync(
            attachments.Select(a => a.CreatedBy)
                .Append(submission.SubmittedBy)
                .Where(id => id.HasValue)
                .Select(id => id!.Value),
            ct);

        return new SubmissionDetailDto
        {
            Id = submission.Id,
            ReferenceNumber = submission.ReferenceNumber ?? string.Empty,
            Status = submission.Status,
            FormId = submission.FormId,
            ModuleId = submission.ModuleId,
            Definition = definition,
            IsHistoricStructure = historic,
            Answers = answers,
            Calculated = calculated,
            HiddenSections = evaluation.HiddenSections,
            SubmittedBy = submission.SubmittedBy,
            SubmittedByName = names.GetValueOrDefault(submission.SubmittedBy, string.Empty),
            SubmittedAtUtc = submission.SubmittedAtUtc,
            Comment = submission.Comment,
            CreatedAtUtc = submission.CreatedAtUtc,
            ModifiedAtUtc = submission.ModifiedAtUtc,
            Approvals = approvals,
            Attachments = attachments.Select(a => new SubmissionAttachmentDto
            {
                Id = a.Id,
                FieldName = a.FieldName,
                FileName = a.FileName,
                ContentType = a.ContentType,
                SizeBytes = a.SizeBytes,
                ContentHash = a.ContentHash,
                CreatedAtUtc = a.CreatedAtUtc,
                UploadedByName = a.CreatedBy is Guid uploader
                    ? names.GetValueOrDefault(uploader, string.Empty)
                    : string.Empty
            }).ToList(),
            History = history
                .Select(e => new SubmissionEventDto
                {
                    Id = e.Id,
                    EventType = e.EventType,
                    FromStatus = e.FromStatus,
                    ToStatus = e.ToStatus,
                    ActorName = e.ActorName,
                    OccurredAtUtc = e.OccurredAtUtc,
                    Detail = e.Detail
                })
                .ToList(),

            // Computed here, once, from the lifecycle rules. Angular renders these
            // and never works them out for itself.
            CanEdit = isOwner && SubmissionLifecycleRules.CanEditAnswers(submission.Status),
            CanSubmit = isOwner && SubmissionLifecycleRules
                .CanTransition(submission.Status, SubmissionStatus.Submitted),
            CanReopen = (isOwner || canApprove) && SubmissionLifecycleRules
                .CanTransition(submission.Status, SubmissionStatus.Draft),
            CanCancel = (isOwner || canApprove) && SubmissionLifecycleRules
                .CanTransition(submission.Status, SubmissionStatus.Cancelled),
            CanDelete = isOwner && SubmissionLifecycleRules.CanDelete(submission.Status),
            CanChangeAttachments = isOwner && SubmissionLifecycleRules
                .CanChangeAttachments(submission.Status)
        };
    }

    private async Task<FormDefinitionContractDto> LiveDefinitionAsync(Guid formId, CancellationToken ct)
    {
        Result<FormDefinitionContractDto> contract = await _structures.GetContractAsync(formId, ct);
        return contract.Succeeded ? contract.Value! : new FormDefinitionContractDto();
    }

    // ----------------------------------------------------------------- shared

    /// <summary>
    /// Writes one line of history.
    ///
    /// Added through the DbSet, NOT through <c>submission.Events</c>. That
    /// distinction is not a style preference — it is the difference between this
    /// working and this failing with:
    ///
    ///   The database operation was expected to affect 1 row(s), but actually
    ///   affected 0 row(s)
    ///
    /// When EF discovers a new child hanging off a tracked parent, it has to guess
    /// whether that child is an insert or an update, and it guesses from whether
    /// the primary key already has a value. Every entity here gets its Guid in the
    /// constructor, so the key is ALWAYS set — EF concluded "this row exists" and
    /// issued an UPDATE against a row that had never been inserted.
    ///
    /// It only bit the paths where the parent is tracked but not itself Added:
    /// submitting a saved draft, reopening, cancelling, attaching a file. Creating
    /// and submitting in one go worked, because there the parent is Added and
    /// everything reachable from it is Added too — no guess is made. That asymmetry
    /// is what made it look like a mystery rather than a bug.
    ///
    /// <c>DbSet.Add</c> has no heuristic. It marks the entity Added, full stop. The
    /// foreign key is set explicitly below, so the navigation was never needed.
    /// </summary>
    private void AddEvent(
        FormSubmission submission,
        SubmissionEventType type,
        SubmissionStatus? from,
        SubmissionStatus? to,
        Guid actor,
        string actorName,
        string? detail)
    {
        _db.SubmissionEvents.Add(new SubmissionEvent
        {
            SubmissionId = submission.Id,
            EventType = type,
            FromStatus = from,
            ToStatus = to,
            ActorId = actor,
            ActorName = actorName,
            OccurredAtUtc = _clock.UtcNow,
            Detail = detail
        });
    }

    /// <summary>
    /// One unit of work, retry-safe.
    ///
    /// EnableRetryOnFailure and a hand-started transaction do not mix — the
    /// execution strategy refuses outright rather than retrying half a transaction.
    /// Wrapping the whole unit is what makes the retry legal.
    ///
    /// The reset at the top is what makes it CORRECT, and it is the part that is
    /// easy to leave out. A rollback undoes the database; it does not undo the
    /// change tracker. So on the second attempt the events and the snapshot the
    /// first attempt added are still sitting there as Added, and running the work
    /// again appends a second copy of each. The visible result is a submission with
    /// two "Submitted" lines in its history — and, worse, a second snapshot row
    /// with the same structure hash, which the unique index refuses, turning a
    /// transient blip into a hard failure.
    /// </summary>
    private async Task InTransactionAsync(Func<Task> work, CancellationToken ct)
    {
        var strategy = _db.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            DiscardPreviousAttempt();

            await using var transaction = await _db.Database.BeginTransactionAsync(ct);

            await work();

            await transaction.CommitAsync(ct);
        });
    }

    /// <summary>
    /// Detaches everything a previous attempt at this unit of work added, so the
    /// next attempt starts from the same place the first one did.
    ///
    /// Only the two child types this service creates inside a transaction. The
    /// submission itself is left alone: re-adding the same instance is a no-op, and
    /// detaching it would lose the answers that were just written onto it.
    ///
    /// Detaching is all that is needed now that both are added through their DbSet
    /// rather than through a navigation — there is no collection left holding a
    /// reference that change detection could put back.
    /// </summary>
    private void DiscardPreviousAttempt()
    {
        foreach (EntityEntry entry in _db.ChangeTracker.Entries().ToList())
        {
            if (entry.State == EntityState.Added &&
                entry.Entity is SubmissionEvent or FormSnapshot)
            {
                entry.State = EntityState.Detached;
            }
        }

    }

    private async Task<string> ActorNameAsync(Guid actor, CancellationToken ct)
        => await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == actor)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync(ct)
           ?? _currentUser.UserName
           ?? "Unknown";

    private async Task<Dictionary<Guid, string>> NamesForAsync(
        IEnumerable<Guid> ids,
        CancellationToken ct)
    {
        Guid[] distinct = ids.Distinct().ToArray();

        if (distinct.Length == 0)
        {
            return [];
        }

        return await _db.Users
            .AsNoTracking()
            .Where(u => distinct.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    /// <summary>
    /// The first text answer on the form, in reading order.
    ///
    /// Textbox only, not textarea: a description field would put four hundred words
    /// into a list column. Not a dropdown either, because "PRODUCTION" is a code,
    /// not a title.
    /// </summary>
    private static string? DeriveTitle(
        FormDefinitionContractDto contract,
        IReadOnlyDictionary<string, object?> answers)
    {
        foreach (FormSectionDto section in contract.Sections.OrderBy(s => s.DisplayOrder))
        {
            foreach (FormRowDto row in section.Rows.OrderBy(r => r.DisplayOrder))
            {
                foreach (FormFieldDto field in row.Fields.OrderBy(f => f.DisplayOrder))
                {
                    if (field.ComponentType != ComponentType.Textbox)
                    {
                        continue;
                    }

                    if (answers.TryGetValue(field.FieldName, out object? value) &&
                        value is string text &&
                        text.Trim().Length > 0)
                    {
                        string trimmed = text.Trim();
                        return trimmed.Length <= 200 ? trimmed : trimmed[..200];
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Phase 10 — every person named in a User field, top level or in a table row,
    /// checked in two queries: they exist and are active, and where the field is
    /// limited to a role, they hold it.
    /// </summary>
    private async Task<AppError?> CheckPeopleAsync(
        FormDefinitionContractDto contract,
        IReadOnlyDictionary<string, object?> answers,
        CancellationToken ct)
    {
        List<(string Key, Guid Person, FormFieldDto Field)> chosen = [];

        foreach (FormFieldDto field in contract.Sections.SelectMany(s => s.Rows).SelectMany(r => r.Fields))
        {
            if (field.ComponentType == ComponentType.User
                && answers.GetValueOrDefault(field.FieldName) is string text
                && Guid.TryParse(text, out Guid person))
            {
                chosen.Add((field.FieldName, person, field));
            }

            if (field.ComponentType == ComponentType.Table
                && answers.GetValueOrDefault(field.FieldName) is IEnumerable<object?> rows)
            {
                int index = 0;

                foreach (object? row in rows)
                {
                    if (row is IReadOnlyDictionary<string, object?> cells)
                    {
                        foreach (FormFieldDto column in field.Columns.Where(c => c.ComponentType == ComponentType.User))
                        {
                            if (cells.GetValueOrDefault(column.FieldName) is string cell && Guid.TryParse(cell, out Guid inRow))
                            {
                                chosen.Add(($"{field.FieldName}[{index}].{column.FieldName}", inRow, column));
                            }
                        }
                    }

                    index++;
                }
            }
        }

        if (chosen.Count == 0)
        {
            return null;
        }

        Guid[] ids = chosen.Select(c => c.Person).Distinct().ToArray();

        HashSet<Guid> active = (await _db.Users
            .AsNoTracking()
            .Where(u => ids.Contains(u.Id) && u.IsActive)
            .Select(u => u.Id)
            .ToListAsync(ct)).ToHashSet();

        var memberships = await _db.UserRoles
            .AsNoTracking()
            .Where(ur => ids.Contains(ur.UserId))
            .Select(ur => new { ur.UserId, ur.RoleId })
            .ToListAsync(ct);

        Dictionary<string, string[]> errors = [];

        foreach ((string key, Guid person, FormFieldDto field) in chosen)
        {
            if (!active.Contains(person))
            {
                errors[key] = [$"The person chosen for {field.Label} was not found, or is no longer active."];
            }
            else if (field.UserRoleId is Guid role && !memberships.Any(m => m.UserId == person && m.RoleId == role))
            {
                errors[key] = [$"The person chosen for {field.Label} must hold the role {field.UserRoleName ?? "the field asks for"}."];
            }
        }

        return errors.Count == 0
            ? null
            : new AppError(
                "validation_failed",
                errors.Count == 1 ? "One field needs attention." : $"{errors.Count} fields need attention.",
                ErrorKind.Validation,
                errors);
    }

    private static AppError ValidationError(SubmissionValidator.Outcome outcome)
    {
        int count = outcome.Errors.Count;

        return new AppError(
            "validation_failed",
            count == 1
                ? "One field needs attention."
                : $"{count} fields need attention.",
            ErrorKind.Validation,
            outcome.Errors);
    }

    private AppError TooLarge() => new(
        "file_too_large",
        $"Files must be {_attachments.MaxSizeMegabytes} MB or smaller.",
        ErrorKind.Validation);

    private static Result<SubmissionDetailDto> NotFound()
        => Result<SubmissionDetailDto>.Failure(
            new AppError("not_found", "That submission was not found.", ErrorKind.NotFound));

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// The user's file name, kept for display and stripped of anything that could
    /// be read as a path. It is never used to open a file — that is what the
    /// generated storage key is for — but it does end up in a Content-Disposition
    /// header, and a newline in there is a response-splitting bug.
    /// </summary>
    private static string SafeFileName(string raw)
    {
        string name = Path.GetFileName(raw ?? string.Empty).Trim();

        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        name = name.Replace('\r', '_').Replace('\n', '_').Replace('"', '_');

        if (name.Length == 0)
        {
            name = "attachment";
        }

        return name.Length <= 260 ? name : name[^260..];
    }

    private static string Sha256(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
