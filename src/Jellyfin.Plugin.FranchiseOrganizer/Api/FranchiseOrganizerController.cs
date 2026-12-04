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
    private readonly Storage.FranchiseSettings _settings;

    /// <summary>Initializes a new instance of the <see cref="FranchiseOrganizerController"/> class.</summary>
    /// <param name="settings">Presentation settings.</param>
    public FranchiseOrganizerController(Storage.FranchiseSettings settings) => _settings = settings;

    /// <summary>Reports that the plugin is loaded. Returns no library data.</summary>
    /// <returns>Status and plugin version.</returns>
    [HttpGet("Health")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<HealthResponse> GetHealth()
        => new HealthResponse("ok", typeof(FranchiseOrganizerController).Assembly.GetName().Version!.ToString(), _settings.Problem);
}
