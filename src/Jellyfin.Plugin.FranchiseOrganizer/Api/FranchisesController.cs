using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Browsing, always as the calling user (D-012). A franchise with nothing visible does not exist.</summary>
[ApiController]
[Authorize]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Franchises")]
[Produces("application/json")]
public class FranchisesController : ControllerBase
{
    private readonly FranchiseStore _store;
    private readonly ReferenceResolver _resolver;
    private readonly IUserLibrary _library;
    private readonly Storage.FranchiseSettings _settings;

    /// <summary>Initializes a new instance of the <see cref="FranchisesController"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="library">User-scoped library.</param>
    /// <param name="settings">Presentation settings (viewing mode visibility).</param>
    public FranchisesController(FranchiseStore store, ReferenceResolver resolver, IUserLibrary library, Storage.FranchiseSettings settings)
    {
        _settings = settings;
        _store = store;
        _resolver = resolver;
        _library = library;
    }

    /// <summary>Lists franchises with at least one visible source.</summary>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>Page of franchises.</returns>
    [HttpGet]
    public async Task<ActionResult<Page<FranchiseSummary>>> List([FromQuery] int startIndex = 0, [FromQuery] int limit = 50)
    {
        ApiRequest.CheckPaging(startIndex, limit);
        if (ApiRequest.UserId(User) is not { } user)
        {
            return Forbid();
        }

        var visible = (await _store.ListAsync().ConfigureAwait(false))
            .Where(f => f.Document.Sources.Any(s => VisibleItem(user, s.Ref) is not null))
            .ToList();
        var page = visible.Skip(startIndex).Take(limit).Select(f => Summary(user, f)).ToList();
        return new Page<FranchiseSummary>(page, visible.Count, startIndex);
    }

    /// <summary>Gets one franchise.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>Franchise.</returns>
    [HttpGet("{id}")]
    public async Task<ActionResult<FranchiseSummary>> Get(Guid id)
    {
        if (ApiRequest.UserId(User) is not { } user)
        {
            return Forbid();
        }

        var (franchise, _) = await LoadVisible(user, id).ConfigureAwait(false);
        return Summary(user, franchise);
    }

    /// <summary>Lists the visible sources (series) of a franchise.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>Page of sources.</returns>
    [HttpGet("{id}/Sources")]
    public async Task<ActionResult<Page<SourceItem>>> Sources(Guid id, [FromQuery] int startIndex = 0, [FromQuery] int limit = 50)
    {
        ApiRequest.CheckPaging(startIndex, limit);
        if (ApiRequest.UserId(User) is not { } user)
        {
            return Forbid();
        }

        var (_, sources) = await LoadVisible(user, id).ConfigureAwait(false);
        var page = sources.Skip(startIndex).Take(limit).ToList();
        var items = _library.Describe(user, page.Select(s => s.ItemId).ToList()).ToDictionary(d => d.Id);
        var result = page.Where(s => items.ContainsKey(s.ItemId)).Select(s => new SourceItem(s.SourceId, items[s.ItemId])).ToList();
        return new Page<SourceItem>(result, sources.Count, startIndex);
    }

    /// <summary>Lists the seasons of a source, discovered at request time.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="sourceId">Source.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>Page of seasons.</returns>
    [HttpGet("{id}/Sources/{sourceId}/Seasons")]
    public async Task<ActionResult<QueryResult<BaseItemDto>>> Seasons(Guid id, Guid sourceId, [FromQuery] int startIndex = 0, [FromQuery] int limit = 50)
    {
        ApiRequest.CheckPaging(startIndex, limit);
        if (ApiRequest.UserId(User) is not { } user)
        {
            return Forbid();
        }

        var series = await SeriesOf(user, id, sourceId).ConfigureAwait(false);
        return _library.Seasons(user, series, startIndex, limit) is { } result ? result : NotFound();
    }

    /// <summary>Lists the episodes of a season.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="sourceId">Source.</param>
    /// <param name="seasonId">Season item ID.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>Page of episodes.</returns>
    [HttpGet("{id}/Sources/{sourceId}/Seasons/{seasonId}/Episodes")]
    public async Task<ActionResult<QueryResult<BaseItemDto>>> Episodes(Guid id, Guid sourceId, Guid seasonId, [FromQuery] int startIndex = 0, [FromQuery] int limit = 50)
    {
        ApiRequest.CheckPaging(startIndex, limit);
        if (ApiRequest.UserId(User) is not { } user)
        {
            return Forbid();
        }

        var series = await SeriesOf(user, id, sourceId).ConfigureAwait(false);
        return _library.Episodes(user, series, seasonId, startIndex, limit) is { } result ? result : NotFound();
    }

    private static FranchiseException NotFoundError() => new(FranchiseError.NotFound, "Franchise not found.");

    private Guid? VisibleItem(Guid user, Model.MediaRef reference)
        => _resolver.Resolve(reference).Item is { } item && _library.CanSee(user, item.Id) ? item.Id : null;

    private FranchiseSummary Summary(Guid user, StoredFranchise franchise)
    {
        var collection = franchise.Document.CollectionId;
        var (hidden, defaultMode) = _settings.ModesOf(franchise.Document.Id);
        return new FranchiseSummary(
            franchise.Document.Id,
            franchise.Document.Name,
            collection is { } id && _library.CanSee(user, id) ? id : null,
            hidden.Count == 0 ? null : hidden,
            defaultMode,
            _settings.InlineViewerOf(franchise.Document.Id));
    }

    private async Task<(StoredFranchise Franchise, List<(Guid SourceId, Guid ItemId)> Sources)> LoadVisible(Guid user, Guid id)
    {
        StoredFranchise? franchise;
        try
        {
            franchise = await _store.GetAsync(id).ConfigureAwait(false);
        }
        catch (FranchiseException ex) when (ex.Error == FranchiseError.Conflict)
        {
            throw NotFoundError(); // Newer schema: unsupported here, and not described to non-administrators.
        }

        if (franchise is null) { throw NotFoundError(); }
        var sources = new List<(Guid SourceId, Guid ItemId)>();
        foreach (var source in franchise.Document.Sources)
        {
            if (VisibleItem(user, source.Ref) is { } item)
            {
                sources.Add((source.Id, item));
            }
        }

        // The same response for "absent" and "nothing visible".
        return sources.Count > 0 ? (franchise, sources) : throw NotFoundError();
    }

    private async Task<Guid> SeriesOf(Guid user, Guid id, Guid sourceId)
    {
        var (_, sources) = await LoadVisible(user, id).ConfigureAwait(false);
        var match = sources.FirstOrDefault(s => s.SourceId == sourceId);
        return match.ItemId != Guid.Empty ? match.ItemId : throw NotFoundError();
    }
}
