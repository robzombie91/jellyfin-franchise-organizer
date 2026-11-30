using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Franchise management. Administrators only (D-012).</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Admin/Franchises")]
[Produces("application/json")]
public class AdminController : ControllerBase
{
    private readonly FranchiseStore _store;
    private readonly ReferenceResolver _resolver;
    private readonly FranchiseEditor _editor;
    private readonly CollectionProjector _projector;
    private readonly IUserLibrary _library;

    /// <summary>Initializes a new instance of the <see cref="AdminController"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="editor">Editor.</param>
    /// <param name="projector">Projector.</param>
    /// <param name="library">User-scoped library.</param>
    public AdminController(FranchiseStore store, ReferenceResolver resolver, FranchiseEditor editor, CollectionProjector projector, IUserLibrary library)
    {
        _store = store;
        _resolver = resolver;
        _editor = editor;
        _projector = projector;
        _library = library;
    }

    /// <summary>Lists all franchises, including broken ones.</summary>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>Page.</returns>
    [HttpGet]
    public async Task<ActionResult<Page<AdminSummary>>> List([FromQuery] int startIndex = 0, [FromQuery] int limit = 50)
    {
        ApiRequest.CheckPaging(startIndex, limit);
        var all = await _store.ListAsync().ConfigureAwait(false);
        var page = all.Skip(startIndex).Take(limit)
            .Select(f => new AdminSummary(
                f.Document.Id,
                f.Document.Name,
                f.ETag,
                f.Document.Sources.Count(s => _resolver.Resolve(s.Ref).Status != ResolutionStatus.Resolved)))
            .ToList();
        return new Page<AdminSummary>(page, all.Count, startIndex);
    }

    /// <summary>Gets the definition and resolution state. The ETag header is required for edits.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>Franchise.</returns>
    [HttpGet("{id}")]
    public async Task<ActionResult<AdminFranchise>> Get(Guid id) => Describe(await Require(id).ConfigureAwait(false));

    /// <summary>Creates a franchise and its collection.</summary>
    /// <param name="request">Request.</param>
    /// <returns>Result.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<ActionResult<WriteResult>> Create([FromBody] CreateFranchiseRequest request)
    {
        var inputs = request.SeriesIds?.Select(i => (SourceInput?)new SourceInput(null, i)).ToList();
        var document = _editor.Apply(FranchiseEditor.Empty(), request.Name, inputs, CanSee);
        await _store.CreateAsync(document).ConfigureAwait(false);
        var result = await Projected(document.Id).ConfigureAwait(false);
        return Created($"FranchiseOrganizer/Admin/Franchises/{document.Id:N}", result);
    }

    /// <summary>Replaces the name and members. Requires If-Match.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">Request.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>Result.</returns>
    [HttpPut("{id}")]
    public async Task<ActionResult<WriteResult>> Update(Guid id, [FromBody] UpdateFranchiseRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
    {
        await _store.UpdateAsync(id, ifMatch, current => _editor.Apply(current, request.Name, request.Sources, CanSee)).ConfigureAwait(false);
        return await Projected(id).ConfigureAwait(false);
    }

    /// <summary>Deletes a franchise. Requires If-Match. The collection is kept unless requested.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="deleteCollection">Also delete the owned collection.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>No content.</returns>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> Delete(Guid id, [FromQuery] bool deleteCollection = false, [FromHeader(Name = "If-Match")] string? ifMatch = null)
    {
        await _projector.DeleteAsync(id, ifMatch, deleteCollection).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>Re-projects the collection.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>Result.</returns>
    [HttpPost("{id}/Sync")]
    public async Task<ActionResult<WriteResult>> Sync(Guid id) => await Projected(id).ConfigureAwait(false);

    // API keys have no user and already hold full administrative access.
    private bool CanSee(Guid itemId) => ApiRequest.UserId(User) is not { } user || _library.CanSee(user, itemId);

    private async Task<StoredFranchise> Require(Guid id)
        => await _store.GetAsync(id).ConfigureAwait(false) ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");

    private async Task<WriteResult> Projected(Guid id)
    {
        var projection = await _projector.SyncAsync(id).ConfigureAwait(false);
        return new WriteResult(Describe(await Require(id).ConfigureAwait(false)), projection);
    }

    private AdminFranchise Describe(StoredFranchise stored)
    {
        var document = stored.Document;
        var sources = document.Sources.Select(s =>
        {
            var resolution = _resolver.Resolve(s.Ref);
            var hidden = resolution.Item is { } found && !CanSee(found.Id);
            var candidates = resolution.Candidates.Where(c => CanSee(c.Id))
                .Select(c => new CandidateInfo(c.Id, c.Name, c.Path, c.ProviderIds))
                .ToList();

            // A stored title or path may describe a candidate the caller cannot see.
            hidden |= resolution.Candidates.Count > candidates.Count;
            return new AdminSource(s.Id, resolution.Status, hidden ? null : resolution.Item?.Id, hidden ? null : s.Ref, candidates);
        }).ToList();

        Response.Headers.ETag = stored.ETag;
        return new AdminFranchise(document.Id, document.Name, document.Revision, stored.ETag, document.CollectionId, sources, document.Views);
    }
}
