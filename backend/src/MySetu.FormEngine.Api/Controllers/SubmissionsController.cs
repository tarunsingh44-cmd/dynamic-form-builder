using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Application.Submissions;
using MySetu.FormEngine.Application.Submissions.Dtos;

namespace MySetu.FormEngine.Api.Controllers;

/// <summary>
/// Every submission of every form in the product.
///
/// There is no IncidentsController and there never will be. Adding a sixth EHS
/// module adds nothing to this file — the form id in the request body is the only
/// thing that differs between filing an incident report and filing a work permit.
///
/// Thin, like the others: each action calls the service and translates one Result.
/// The permission attributes are the gate, and they are checked against the claims
/// on the validated token. Whatever Angular believes about the user is irrelevant
/// here; narrowing a list to "your own" happens inside the service, from the token,
/// never from a flag in the query string.
/// </summary>
[ApiController]
[Route("api/submissions")]
[Produces("application/json")]
[Authorize]
public sealed class SubmissionsController : ControllerBase
{
    private readonly ISubmissionService _submissions;

    public SubmissionsController(ISubmissionService submissions) => _submissions = submissions;

    /// <summary>
    /// The submissions this caller may see, filtered and paged.
    ///
    /// Gated on read.own rather than read.all: everyone who can file a form can see
    /// a list. What that list CONTAINS is decided in the service from the caller's
    /// permissions — someone without read.all gets their own and nothing else, and
    /// nobody sees anyone else's draft.
    /// </summary>
    [HttpGet]
    [Authorize(Permissions.SubmissionReadOwn)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<SubmissionListItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(
        [FromQuery] PagedRequest paging,
        [FromQuery] SubmissionQuery query,
        CancellationToken ct)
    {
        Result<PagedResult<SubmissionListItemDto>> result =
            await _submissions.SearchAsync(paging, query, ct);

        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// One submission, with the definition to render it, its files and its history.
    ///
    /// For a submitted record the definition is the SNAPSHOT it was filed under, so
    /// a report from two years ago still renders as the form that was filled in
    /// rather than as whatever the form looks like today.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize(Permissions.SubmissionReadOwn)]
    [ProducesResponseType(typeof(ApiResponse<SubmissionDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        Result<SubmissionDetailDto> result = await _submissions.GetAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Starts a submission, and hands it in too when <c>submit</c> is set — which is
    /// what the Submit button on a freshly opened form does. Saving a draft first is
    /// a convenience, not a required step.
    /// </summary>
    [HttpPost]
    [Authorize(Permissions.SubmissionCreate)]
    [ProducesResponseType(typeof(ApiResponse<SubmissionDetailDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        [FromBody] CreateSubmissionRequest request,
        CancellationToken ct)
    {
        Result<SubmissionDetailDto> result = await _submissions.CreateAsync(request, ct);
        return result.ToCreatedResult(HttpContext, $"/api/submissions/{result.Value?.Id}");
    }

    /// <summary>Replaces the answers on a draft, optionally handing it in.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Permissions.SubmissionCreate)]
    [ProducesResponseType(typeof(ApiResponse<SubmissionDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Save(
        Guid id,
        [FromBody] SaveSubmissionRequest request,
        CancellationToken ct)
    {
        Result<SubmissionDetailDto> result = await _submissions.SaveAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Submitted back to Draft, so a mistake can be fixed in place instead of being
    /// filed a second time. The reopen is written to the history either way.
    /// </summary>
    [HttpPost("{id:guid}/reopen")]
    [Authorize(Permissions.SubmissionCreate)]
    [ProducesResponseType(typeof(ApiResponse<SubmissionDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reopen(
        Guid id,
        [FromBody] SubmissionReasonRequest request,
        CancellationToken ct)
    {
        Result<SubmissionDetailDto> result = await _submissions.ReopenAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>Withdraws it. The row is kept — "this was cancelled" is itself a fact.</summary>
    [HttpPost("{id:guid}/cancel")]
    [Authorize(Permissions.SubmissionCreate)]
    [ProducesResponseType(typeof(ApiResponse<SubmissionDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(
        Guid id,
        [FromBody] SubmissionReasonRequest request,
        CancellationToken ct)
    {
        Result<SubmissionDetailDto> result = await _submissions.CancelAsync(id, request, ct);
        return result.ToActionResult(HttpContext);
    }

    /// <summary>Deletes a draft. Anything handed in must be cancelled instead.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Permissions.SubmissionCreate)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        Result result = await _submissions.DeleteAsync(id, ct);
        return result.ToActionResult(HttpContext);
    }

    // --------------------------------------------------------------- files

    /// <summary>
    /// Attaches a file.
    ///
    /// <c>[RequestSizeLimit]</c> is the outer wall: it refuses an oversized body at
    /// the framework level, before a single byte is written to disk. The service
    /// checks the configured limit again afterwards, because this attribute is a
    /// compile-time constant and the tenant's limit is configuration.
    /// </summary>
    [HttpPost("{id:guid}/attachments")]
    [Authorize(Permissions.SubmissionCreate)]
    [RequestSizeLimit(64 * 1024 * 1024)]
    [ProducesResponseType(typeof(ApiResponse<SubmissionAttachmentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddAttachment(
        Guid id,
        IFormFile file,
        [FromForm] string? fieldName,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            Result<SubmissionAttachmentDto> empty = Result<SubmissionAttachmentDto>.Failure(
                "empty_file", "Choose a file to attach.");

            return empty.ToActionResult(HttpContext);
        }

        await using Stream content = file.OpenReadStream();

        Result<SubmissionAttachmentDto> result = await _submissions.AddAttachmentAsync(
            id,
            new AttachmentUpload
            {
                Content = content,
                FileName = file.FileName,
                ContentType = file.ContentType,
                Length = file.Length,
                FieldName = fieldName
            },
            ct);

        return result.ToActionResult(HttpContext);
    }

    /// <summary>
    /// Streams a file back.
    ///
    /// The only endpoint in the engine that does not answer with the ApiResponse
    /// envelope, because the body IS the file. Angular's error interceptor already
    /// handles a non-JSON error on this path.
    /// </summary>
    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    [Authorize(Permissions.SubmissionReadOwn)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DownloadAttachment(
        Guid id,
        Guid attachmentId,
        CancellationToken ct)
    {
        Result<AttachmentDownload> result = await _submissions.OpenAttachmentAsync(id, attachmentId, ct);

        if (result.Failed)
        {
            return result.ToActionResult(HttpContext);
        }

        AttachmentDownload file = result.Value!;

        // Always an attachment, never inline. Rendering a user-supplied file inline
        // on the API's own origin is how an uploaded HTML file becomes a script
        // running with the user's session.
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpDelete("{id:guid}/attachments/{attachmentId:guid}")]
    [Authorize(Permissions.SubmissionCreate)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveAttachment(
        Guid id,
        Guid attachmentId,
        CancellationToken ct)
    {
        Result result = await _submissions.RemoveAttachmentAsync(id, attachmentId, ct);
        return result.ToActionResult(HttpContext);
    }
}
