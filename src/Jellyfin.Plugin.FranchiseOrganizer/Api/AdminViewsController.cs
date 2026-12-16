using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>
/// Organizing a franchise: views, entries (series, seasons, movies, specials and other items, groups), their
/// order and per-section names. Administrators only. Every change needs If-Match and nothing changes media or metadata.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Admin/Franchises/{id}/Views")]
[Produces("application/json")]
public class AdminViewsController : ControllerBase
{
    private readonly FranchiseStore _store;
    private readonly ViewEditor _editor;
    private readonly CollectionProjector _projector;
    private readonly AdminDescriber _describer;
    private readonly IUserLibrary _library;

    /// <summary>Initializes a new instance of the <see cref="AdminViewsController"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="editor">Editor.</param>
    /// <param name="projector">Projector.</param>
    /// <param name="describer">Describer.</param>
    /// <param name="library">User-scoped library.</param>
    public AdminViewsController(FranchiseStore store, ViewEditor editor, CollectionProjector projector, AdminDescriber describer, IUserLibrary library)
    {
        _store = store;
        _editor = editor;
        _projector = projector;
        _describer = describer;
        _library = library;
    }

    /// <summary>Creates a view, optionally copying another.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">Request.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPost]
    public Task<ActionResult<WriteResult>> CreateView(Guid id, [FromBody] CreateViewRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.CreateView(d, request));

    /// <summary>Renames a view or changes its default presentation.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="request">Request.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPut("{viewId}")]
    public Task<ActionResult<WriteResult>> UpdateView(Guid id, Guid viewId, [FromBody] UpdateViewRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.UpdateView(d, viewId, request));

    /// <summary>Deletes a view. The last view cannot be deleted.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpDelete("{viewId}")]
    public Task<ActionResult<WriteResult>> DeleteView(Guid id, Guid viewId, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.DeleteView(d, viewId));

    /// <summary>Adds an entry: a series, one season, a movie or episode (item), or a group.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="request">Request.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPost("{viewId}/Nodes")]
    public Task<ActionResult<WriteResult>> AddNode(Guid id, Guid viewId, [FromBody] AddNodeRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.AddNode(d, viewId, request, CanSee));

    /// <summary>Removes an entry.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Node.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpDelete("{viewId}/Nodes/{nodeId}")]
    public Task<ActionResult<WriteResult>> RemoveNode(Guid id, Guid viewId, Guid nodeId, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.RemoveNode(d, viewId, nodeId));

    /// <summary>Moves an entry, in the view or into or out of a group.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Node.</param>
    /// <param name="request">Target.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPost("{viewId}/Nodes/{nodeId}/Move")]
    public Task<ActionResult<WriteResult>> MoveNode(Guid id, Guid viewId, Guid nodeId, [FromBody] MoveNodeRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.MoveNode(d, viewId, nodeId, request));

    /// <summary>Sets the virtual name, number, position or hidden flag of a section. Sending none of them removes the override.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="request">Override.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPut("{viewId}/Overrides")]
    public Task<ActionResult<WriteResult>> SetOverride(Guid id, Guid viewId, [FromBody] SetOverrideRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.SetOverride(d, viewId, request));

    /// <summary>Sets a sort date, or hides one entry. Sending neither removes the override.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="request">Override.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPut("{viewId}/EntryOverrides")]
    public Task<ActionResult<WriteResult>> SetEntryOverride(Guid id, Guid viewId, [FromBody] SetEntryOverrideRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.SetEntryOverride(d, viewId, request));

    /// <summary>Places an item between the episodes of a series.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Item entry.</param>
    /// <param name="request">Anchor.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPut("{viewId}/Nodes/{nodeId}/Anchor")]
    public Task<ActionResult<WriteResult>> SetAnchor(Guid id, Guid viewId, Guid nodeId, [FromBody] SetAnchorRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.SetAnchor(d, viewId, nodeId, request, CanSee));

    /// <summary>Removes an item's anchor.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Item entry.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpDelete("{viewId}/Nodes/{nodeId}/Anchor")]
    public Task<ActionResult<WriteResult>> ClearAnchor(Guid id, Guid viewId, Guid nodeId, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.ClearAnchor(d, viewId, nodeId));

    /// <summary>Limits a season entry to a range of episodes, or shows the whole season again when neither end is sent.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Season entry.</param>
    /// <param name="request">Range.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPut("{viewId}/Nodes/{nodeId}/Range")]
    public Task<ActionResult<WriteResult>> SetEpisodeRange(Guid id, Guid viewId, Guid nodeId, [FromBody] SetEpisodeRangeRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
        => Edit(id, ifMatch, d => _editor.SetEpisodeRange(d, viewId, nodeId, request));

    // API keys have no user and already hold full administrative access.
    private bool CanSee(Guid itemId) => ApiRequest.UserId(User) is not { } user || _library.CanSee(user, itemId);

    private async Task<ActionResult<WriteResult>> Edit(Guid id, string? ifMatch, Func<Model.FranchiseDocument, Model.FranchiseDocument> change)
    {
        await _store.UpdateAsync(id, ifMatch, change).ConfigureAwait(false);

        // Sources may have changed, so the collection is projected again.
        var projection = await _projector.SyncAsync(id).ConfigureAwait(false);
        var stored = await _store.GetAsync(id).ConfigureAwait(false) ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");
        Response.Headers.ETag = stored.ETag;
        return new WriteResult(_describer.Describe(stored, CanSee), projection);
    }
}
