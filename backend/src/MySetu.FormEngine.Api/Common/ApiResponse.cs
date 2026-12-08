using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Application.Common;

namespace MySetu.FormEngine.Api.Common;

/// <summary>
/// One response envelope for every endpoint. Angular has a single interceptor that
/// unwraps it, so no feature ever hand-rolls its own success/error shape.
/// </summary>
public sealed class ApiResponse<T>
{
    public bool Success { get; init; }
    public T? Data { get; init; }
    public ApiErrorBody? Error { get; init; }
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;

    public static ApiResponse<T> Ok(T data) => new() { Success = true, Data = data };

    public static ApiResponse<T> Fail(ApiErrorBody error) => new() { Success = false, Error = error };
}

public sealed class ApiErrorBody
{
    public string Code { get; init; } = "error";
    public string Message { get; init; } = "Request failed.";
    public IReadOnlyDictionary<string, string[]>? FieldErrors { get; init; }

    /// <summary>Correlates a client-visible failure with the server log entry.</summary>
    public string? TraceId { get; init; }
}

/// <summary>
/// Result -> HTTP translation lives here and only here. Controllers stay thin:
/// they call a service and return result.ToActionResult().
/// </summary>
public static class ResultExtensions
{
    public static IActionResult ToActionResult<T>(this Result<T> result, HttpContext http)
        => result.Succeeded
            ? new OkObjectResult(ApiResponse<T>.Ok(result.Value!))
            : Error<T>(result.Error, http);

    public static IActionResult ToActionResult(this Result result, HttpContext http)
        => result.Succeeded
            ? new OkObjectResult(ApiResponse<object>.Ok(new { }))
            : Error<object>(result.Error, http);

    public static IActionResult ToCreatedResult<T>(this Result<T> result, HttpContext http, string location)
        => result.Succeeded
            ? new CreatedResult(location, ApiResponse<T>.Ok(result.Value!))
            : Error<T>(result.Error, http);

    private static IActionResult Error<T>(AppError? error, HttpContext http)
    {
        error ??= new AppError("error", "Request failed.", ErrorKind.Unexpected);

        ApiResponse<T> body = ApiResponse<T>.Fail(new ApiErrorBody
        {
            Code = error.Code,
            Message = error.Message,
            FieldErrors = error.FieldErrors,
            TraceId = http.TraceIdentifier
        });

        return new ObjectResult(body) { StatusCode = ToStatusCode(error.Kind) };
    }

    public static int ToStatusCode(ErrorKind kind) => kind switch
    {
        ErrorKind.Validation => StatusCodes.Status400BadRequest,
        ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErrorKind.Conflict => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status500InternalServerError
    };
}
