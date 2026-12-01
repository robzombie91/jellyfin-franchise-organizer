using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Browsing the organized view of a franchise, as the calling user. Hidden and inaccessible items are left out.</summary>
[ApiController]
[Authorize]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Franchises/{id}/Views")]
[Produces("application/json")]
public class ViewsController : ControllerBase
{
    private readonly ViewBrowser _browser;

    /// <summary>Initializes a new instance of the <see cref="ViewsController"/> class.</summary>
    /// <param name="browser">Browser.</param>
    public ViewsController(ViewBrowser browser)
    {
        _browser = browser;
    }

    /// <summary>Lists the views.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>Views.</returns>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ViewSummary>>> Views(Guid id)
        => ApiRequest.UserId(User) is not { } user ? Forbid() : Ok(await _browser.ViewsAsync(user, id).ConfigureAwait(false));

    /// <summary>Lists the sections of a view in order. Flat presentation lists every season of every series directly.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="presentation">grouped or flat; the view's default if omitted.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>Page of sections.</returns>
    [HttpGet("{viewId}/Sections")]
    public async Task<ActionResult<Page<SectionDto>>> Sections(Guid id, Guid viewId, [FromQuery] string? presentation = null, [FromQuery] int startIndex = 0, [FromQuery] int limit = 50)
    {
        ApiRequest.CheckPaging(startIndex, limit);
        if (ApiRequest.UserId(User) is not { } user) { return Forbid(); }
        bool? flat = presentation switch
        {
            null => null,
            var p when p.Equals("flat", StringComparison.OrdinalIgnoreCase) => true,
            var p when p.Equals("grouped", StringComparison.OrdinalIgnoreCase) => false,
            _ => throw new Services.FranchiseException(Services.FranchiseError.Invalid, "presentation must be grouped or flat.")
        };
        return await _browser.SectionsAsync(user, id, viewId, flat, startIndex, limit).ConfigureAwait(false);
    }

    /// <summary>Lists what a section holds.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Node of the section.</param>
    /// <param name="season">Season number, for a series node in flat presentation.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>Page of Jellyfin items.</returns>
    [HttpGet("{viewId}/Sections/{nodeId}/Items")]
    public async Task<ActionResult<QueryResult<BaseItemDto>>> Items(Guid id, Guid viewId, Guid nodeId, [FromQuery] int? season = null, [FromQuery] int startIndex = 0, [FromQuery] int limit = 50)
    {
        ApiRequest.CheckPaging(startIndex, limit);
        return ApiRequest.UserId(User) is not { } user ? Forbid() : await _browser.ItemsAsync(user, id, viewId, nodeId, season, startIndex, limit).ConfigureAwait(false);
    }
}
