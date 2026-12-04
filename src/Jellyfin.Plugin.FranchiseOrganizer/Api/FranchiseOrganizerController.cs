using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>REST API. Every endpoint requires an authenticated Jellyfin user (D-012).</summary>
[ApiController]
[Authorize]
[Route("FranchiseOrganizer")]
[Produces("application/json")]
public class FranchiseOrganizerController : ControllerBase
{
    /// <summary>Reports that the plugin is loaded. Returns no library data.</summary>
    /// <returns>Status and plugin version.</returns>
    [HttpGet("Health")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<HealthResponse> GetHealth()
        => new HealthResponse("ok", typeof(FranchiseOrganizerController).Assembly.GetName().Version!.ToString());
}
