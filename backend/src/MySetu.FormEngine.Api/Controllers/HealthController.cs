using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Api.Controllers;

[ApiController]
[Route("api/health")]
[AllowAnonymous]
[Produces("application/json")]
public sealed class HealthController : ControllerBase
{
    private readonly AppDbContext _db;

    public HealthController(AppDbContext db) => _db = db;

    /// <summary>Liveness — answers without touching the database.</summary>
    [HttpGet]
    public IActionResult Get() => Ok(ApiResponse<object>.Ok(new
    {
        status = "ok",
        service = "MySetu.FormEngine.Api",
        utc = DateTimeOffset.UtcNow
    }));

    /// <summary>Readiness — verifies the database is reachable and migrated.</summary>
    [HttpGet("ready")]
    public async Task<IActionResult> Ready(CancellationToken ct)
    {
        bool canConnect = await _db.Database.CanConnectAsync(ct);

        IEnumerable<string> pending = canConnect
            ? await _db.Database.GetPendingMigrationsAsync(ct)
            : [];

        string[] pendingList = pending.ToArray();

        var payload = new
        {
            database = canConnect ? "up" : "down",
            pendingMigrations = pendingList
        };

        return canConnect && pendingList.Length == 0
            ? Ok(ApiResponse<object>.Ok(payload))
            : StatusCode(StatusCodes.Status503ServiceUnavailable, ApiResponse<object>.Ok(payload));
    }
}
