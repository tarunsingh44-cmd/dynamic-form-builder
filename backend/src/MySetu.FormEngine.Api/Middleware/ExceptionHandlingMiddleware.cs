using System.Text.Json;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Common.Errors;

namespace MySetu.FormEngine.Api.Middleware;

/// <summary>
/// Catches anything a service did not turn into a Result and answers with the same
/// envelope as every other endpoint. Internal detail is logged, never returned —
/// except in Development, where the message is included to speed up debugging.
/// </summary>
public sealed class ExceptionHandlingMiddleware
{
    /// <summary>Nginx's "client closed request"; not defined in StatusCodes.</summary>
    private const int ClientClosedRequest = 499;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IHostEnvironment _environment;

    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger,
        IHostEnvironment environment)
    {
        _next = next;
        _logger = logger;
        _environment = environment;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (ValidationAppException ex)
        {
            await WriteAsync(context, new ApiErrorBody
            {
                Code = ex.Code,
                Message = ex.Message,
                FieldErrors = ex.FieldErrors,
                TraceId = context.TraceIdentifier
            }, ResultExtensions.ToStatusCode(ex.Kind));
        }
        catch (AppException ex)
        {
            _logger.LogWarning(ex, "Handled application error {Code} on {Path}", ex.Code, context.Request.Path);

            await WriteAsync(context, new ApiErrorBody
            {
                Code = ex.Code,
                Message = ex.Message,
                TraceId = context.TraceIdentifier
            }, ResultExtensions.ToStatusCode(ex.Kind));
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client went away; nothing to report.
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = ClientClosedRequest;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception on {Method} {Path} (trace {TraceId})",
                context.Request.Method, context.Request.Path, context.TraceIdentifier);

            await WriteAsync(context, new ApiErrorBody
            {
                Code = "unexpected_error",
                Message = _environment.IsDevelopment()
                    ? ex.Message
                    : "An unexpected error occurred. Quote the trace id when reporting it.",
                TraceId = context.TraceIdentifier
            }, StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task WriteAsync(HttpContext context, ApiErrorBody error, int statusCode)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";

        ApiResponse<object> body = ApiResponse<object>.Fail(error);
        await context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonOptions));
    }
}
