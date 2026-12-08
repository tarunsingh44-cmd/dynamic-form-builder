using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Infrastructure.Setup;

namespace MySetu.FormEngine.Api.Controllers;

/// <summary>
/// Phase 12C — the Database page (Administration › Database).
///
///   GET  /api/system/database                    read    which database, reachable or not, applied and pending updates
///   POST /api/system/database/test               read    tests the connection in use
///   GET  /api/system/database/migrate            read    progress of the last update run
///   POST /api/system/database/migrate            manage  applies pending updates (backup must be confirmed)
///   POST /api/system/database/connection/test    manage  tests proposed details for the same database type
///   POST /api/system/database/connection         manage  saves them and restarts the API
///
/// Testing proposed details needs manage, not read: it makes the server open a
/// connection to whatever host it is given.
/// </summary>
[ApiController]
[Route("api/system/database")]
[Produces("application/json")]
[Authorize]
public sealed class SystemDatabaseController : ControllerBase
{
    private readonly DatabaseAdminService _database;
    private readonly ICurrentUser _currentUser;

    public SystemDatabaseController(DatabaseAdminService database, ICurrentUser currentUser)
    {
        _database = database;
        _currentUser = currentUser;
    }

    [HttpGet]
    [Authorize(Permissions.SystemDatabaseRead)]
    [ProducesResponseType(typeof(ApiResponse<DatabaseStatusDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct)
        => Ok(ApiResponse<DatabaseStatusDto>.Ok(await _database.GetStatusAsync(ct)));

    [HttpPost("test")]
    [Authorize(Permissions.SystemDatabaseRead)]
    [ProducesResponseType(typeof(ApiResponse<ConnectionTestResult>), StatusCodes.Status200OK)]
    public async Task<IActionResult> TestCurrent(CancellationToken ct)
        => Ok(ApiResponse<ConnectionTestResult>.Ok(await _database.TestCurrentAsync(ct)));

    [HttpGet("migrate")]
    [Authorize(Permissions.SystemDatabaseRead)]
    [ProducesResponseType(typeof(ApiResponse<MigrationJobDto>), StatusCodes.Status200OK)]
    public IActionResult MigrationProgress()
        => Ok(ApiResponse<MigrationJobDto?>.Ok(_database.CurrentMigration()));

    [HttpPost("migrate")]
    [Authorize(Permissions.SystemDatabaseManage)]
    [ProducesResponseType(typeof(ApiResponse<MigrationJobDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ApplyMigrations([FromBody] ApplyMigrationsRequest request, CancellationToken ct)
    {
        Result<MigrationJobDto> result = await _database.StartMigrationsAsync(request, Actor(), ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("connection/test")]
    [Authorize(Permissions.SystemDatabaseManage)]
    [ProducesResponseType(typeof(ApiResponse<ConnectionTestResult>), StatusCodes.Status200OK)]
    public async Task<IActionResult> TestProposed([FromBody] DatabaseConnectionRequest request, CancellationToken ct)
    {
        Result<ConnectionTestResult> result = await _database.TestProposedAsync(request, ct);
        return result.ToActionResult(HttpContext);
    }

    [HttpPost("connection")]
    [Authorize(Permissions.SystemDatabaseManage)]
    [ProducesResponseType(typeof(ApiResponse<ChangeConnectionResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangeConnection([FromBody] DatabaseConnectionRequest request, CancellationToken ct)
    {
        Result<ChangeConnectionResultDto> result = await _database.ChangeConnectionAsync(request, Actor(), ct);
        return result.ToActionResult(HttpContext);
    }

    private string Actor() => _currentUser.UserName ?? _currentUser.UserId?.ToString() ?? "unknown";
}
