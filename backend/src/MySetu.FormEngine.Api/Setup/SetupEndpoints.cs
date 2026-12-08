using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Infrastructure.Setup;

namespace MySetu.FormEngine.Api.Setup;

/// <summary>
/// Phase 12B — the Setup page's API, in the same response envelope as every other
/// endpoint.
///
///   GET  /api/setup/status            anyone: is setup needed, and the database choices
///   POST /api/setup/verify-key        key: checks the setup key
///   POST /api/setup/test-connection   key: tries the connection details
///   POST /api/setup/install           key: validates and starts the install
///   GET  /api/setup/install           key: install progress
///
/// The key travels in the X-Setup-Key header. These endpoints exist only while the
/// API has no database; afterwards only the status remains, and it answers
/// "required: false".
/// </summary>
public static class SetupEndpoints
{
    public const string KeyHeader = "X-Setup-Key";

    /// <summary>Setup mode: the whole Setup API.</summary>
    public static RouteGroupBuilder MapSetupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder setup = endpoints.MapGroup("/api/setup");

        setup.MapGet("/status", (SetupService service) => Ok(service.GetStatus()));

        setup.MapPost("/verify-key", (HttpContext http, SetupService service) =>
            service.CheckKey(KeyFrom(http)) is { } refused
                ? Fail(refused, http)
                : Ok(new { valid = true }));

        setup.MapPost("/test-connection", async (HttpContext http, SetupService service, SetupDatabaseRequest request, CancellationToken ct) =>
        {
            if (service.CheckKey(KeyFrom(http)) is { } refused)
            {
                return Fail(refused, http);
            }

            Result<ConnectionTestResult> result = await service.TestConnectionAsync(request, ct);
            return result.Succeeded ? Ok(result.Value!) : Fail(result.Error!, http);
        });

        setup.MapPost("/install", async (HttpContext http, SetupService service, SetupInstallRequest request, CancellationToken ct) =>
        {
            if (service.CheckKey(KeyFrom(http)) is { } refused)
            {
                return Fail(refused, http);
            }

            Result<InstallStatusDto> result = await service.StartInstallAsync(request, ct);
            return result.Succeeded ? Ok(result.Value!, StatusCodes.Status202Accepted) : Fail(result.Error!, http);
        });

        setup.MapGet("/install", (HttpContext http, SetupService service) =>
            service.CheckKey(KeyFrom(http)) is { } refused
                ? Fail(refused, http)
                : Ok(service.CurrentInstall()));

        return setup;
    }

    /// <summary>Normal mode: only the status, so the Angular app knows setup is done.</summary>
    public static void MapSetupStatus(this IEndpointRouteBuilder endpoints)
        => endpoints.MapGet("/api/setup/status", () => Ok(new SetupStatusDto(false))).AllowAnonymous();

    private static string? KeyFrom(HttpContext http) => http.Request.Headers[KeyHeader].FirstOrDefault();

    private static IResult Ok<T>(T data, int statusCode = StatusCodes.Status200OK)
        => Results.Json(ApiResponse<T>.Ok(data), statusCode: statusCode);

    private static IResult Fail(AppError error, HttpContext http)
        => Results.Json(
            ApiResponse<object>.Fail(new ApiErrorBody
            {
                Code = error.Code,
                Message = error.Message,
                FieldErrors = error.FieldErrors,
                TraceId = http.TraceIdentifier
            }),
            statusCode: error.Code == "setup_locked"
                ? StatusCodes.Status429TooManyRequests
                : ResultExtensions.ToStatusCode(error.Kind));
}
