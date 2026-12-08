using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySetu.FormEngine.Api.Common;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Dashboard;

namespace MySetu.FormEngine.Api.Controllers;

/// <summary>
/// Phase 10 — the home page's statistics. Any signed-in user may ask; what comes
/// back depends on their permissions, decided in the service.
/// </summary>
[ApiController]
[Route("api/dashboard")]
[Produces("application/json")]
[Authorize]
public sealed class DashboardController : ControllerBase
{
    private readonly IDashboardService _dashboard;

    public DashboardController(IDashboardService dashboard) => _dashboard = dashboard;

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<DashboardDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        Result<DashboardDto> result = await _dashboard.GetAsync(ct);
        return result.ToActionResult(HttpContext);
    }
}
