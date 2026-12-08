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
    /// <param name="ifRevision">The <c>revision</c> of the first page; if the franchise or library changed since, the answer is 412 and the client starts again.</param>
    /// <returns>Page of sections.</returns>
    [HttpGet("{viewId}/Sections")]
    public async Task<ActionResult<Page<SectionDto>>> Sections(Guid id, Guid viewId, [FromQuery] string? presentation = null, [FromQuery] int startIndex = 0, [FromQuery] int limit = 50, [FromQuery] string? ifRevision = null)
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
        return await _browser.SectionsAsync(user, id, viewId, flat, startIndex, limit, ifRevision).ConfigureAwait(false);
    }

    /// <summary>
    /// The view as one stream of playable items, in manual or chronological order, paged. Entries are Jellyfin's own
    /// items with the user's watch state. Only the requested page is loaded.
    /// </summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="order">manual or chronological; the view's default if omitted.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="ifRevision">The <c>revision</c> of the first page; if the franchise or library changed since, the answer is 412 and the client starts again.</param>
    /// <returns>Page of entries.</returns>
    [HttpGet("{viewId}/Timeline")]
    public async Task<ActionResult<Page<TimelineEntryDto>>> Timeline(Guid id, Guid viewId, [FromQuery] string? order = null, [FromQuery] int startIndex = 0, [FromQuery] int limit = 50, [FromQuery] string? ifRevision = null)
    {
        ApiRequest.CheckPaging(startIndex, limit);
        return ApiRequest.UserId(User) is not { } user ? Forbid() : await _browser.TimelineAsync(user, id, viewId, Order(order), startIndex, limit, ifRevision).ConfigureAwait(false);
    }

    /// <summary>The whole timeline as a compact outline (names, numbers, sections), for search and jump in the franchise page. Same entries, order and visibility as the timeline pages.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="order">manual or chronological; the view's default if omitted.</param>
    /// <returns>The outline.</returns>
    [HttpGet("{viewId}/Timeline/Outline")]
    public async Task<ActionResult<TimelineOutline>> Outline(Guid id, Guid viewId, [FromQuery] string? order = null)
        => ApiRequest.UserId(User) is not { } user ? Forbid() : await _browser.OutlineAsync(user, id, viewId, Order(order)).ConfigureAwait(false);

    /// <summary>The first entry the user has not played, in timeline order, with its place in the timeline.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="order">manual or chronological; the view's default if omitted.</param>
    /// <returns>The entry, or no content when everything is played.</returns>
    [HttpGet("{viewId}/Timeline/Next")]
    public async Task<ActionResult<TimelineEntryDto>> Next(Guid id, Guid viewId, [FromQuery] string? order = null)
    {
        if (ApiRequest.UserId(User) is not { } user) { return Forbid(); }
        return await _browser.NextAsync(user, id, viewId, Order(order)).ConfigureAwait(false) is { } next ? next : NoContent();
    }

    private static TimelineOrder? Order(string? order) => order switch
    {
        null => null,
        var o when o.Equals("manual", StringComparison.OrdinalIgnoreCase) => TimelineOrder.Manual,
        var o when o.Equals("chronological", StringComparison.OrdinalIgnoreCase) => TimelineOrder.Chronological,
        _ => throw new Services.FranchiseException(Services.FranchiseError.Invalid, "order must be manual or chronological.")
    };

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
