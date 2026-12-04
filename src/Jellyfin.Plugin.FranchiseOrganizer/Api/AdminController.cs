using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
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
    private readonly AdminDescriber _describer;
    private readonly FranchiseEditor _editor;
    private readonly CollectionProjector _projector;
    private readonly IUserLibrary _library;
    private readonly FranchiseSettings _settings;

    /// <summary>Initializes a new instance of the <see cref="AdminController"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="editor">Editor.</param>
    /// <param name="projector">Projector.</param>
    /// <param name="library">User-scoped library.</param>
    /// <param name="describer">Describer.</param>
    /// <param name="settings">Presentation settings.</param>
    public AdminController(FranchiseStore store, ReferenceResolver resolver, FranchiseEditor editor, CollectionProjector projector, IUserLibrary library, AdminDescriber describer, FranchiseSettings settings)
    {
        _settings = settings;
        _describer = describer;
        _store = store;
        _resolver = resolver;
        _editor = editor;
        _projector = projector;
        _library = library;
    }

    /// <summary>Whether library listings replace the franchise's original items with the franchise (off by default).</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>The setting.</returns>
    [HttpGet("{id}/Hiding")]
    public async Task<ActionResult<HidingSetting>> Hiding(Guid id)
        => await _store.GetAsync(id).ConfigureAwait(false) is null ? NotFound() : new HidingSetting(_settings.HidesOriginals(id));

    /// <summary>
    /// Turns hiding of the originals on or off. Stored outside the franchise document, so the document, its revision and
    /// its ETag do not change; it takes effect on the next page load of any client.
    /// </summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">New state.</param>
    /// <returns>The setting.</returns>
    [HttpPut("{id}/Hiding")]
    public async Task<ActionResult<HidingSetting>> SetHiding(Guid id, [FromBody] HidingSetting request)
    {
        if (await _store.GetAsync(id).ConfigureAwait(false) is null) { return NotFound(); }
        _settings.SetHideOriginals(id, request.Enabled);
        return new HidingSetting(request.Enabled);
    }

    /// <summary>How the franchise is presented in Jellyfin Web libraries. The ETag header carries the version to send back as If-Match.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>The settings.</returns>
    [HttpGet("{id}/Presentation")]
    public async Task<ActionResult<PresentationSetting>> Presentation(Guid id)
        => await _store.GetAsync(id).ConfigureAwait(false) is not { } stored ? NotFound() : Versioned(PresentationOf(stored.Document));

    private ActionResult<PresentationSetting> Versioned(PresentationSetting setting)
    {
        Response.Headers.ETag = setting.Version;
        return setting;
    }

    private PresentationSetting PresentationOf(FranchiseDocument doc)
    {
        var id = doc.Id;
        var chosen = _settings.DisplayLibrariesOf(id);
        var now = DisplayLibrary.ResolveAll(chosen, _library.AllLibraries(), out var gone);
        var warnings = new List<string>();
        if (gone > 0)
        {
            warnings.Add(gone == chosen.Count ? "Every chosen display library no longer exists, so the franchise is shown automatically (in each library holding a member). Choose new display libraries."
                : $"{gone} chosen display librar{(gone == 1 ? "y" : "ies")} no longer exist{(gone == 1 ? "s" : string.Empty)} and {(gone == 1 ? "is" : "are")} ignored.");
        }

        var art = _settings.ArtworkOf(id);
        var poster = ItemOfSource(doc, art.PosterSourceId);
        var backdrop = ItemOfSource(doc, art.BackdropSourceId);
        if (art.PosterSourceId is not null && poster is null) { warnings.Add("The chosen poster's source is no longer available, so the poster is automatic. Choose another."); }
        if (art.BackdropSourceId is not null && backdrop is null) { warnings.Add("The chosen backdrop's source is no longer available, so the backdrop is automatic. Choose another."); }
        return new PresentationSetting(_settings.ShowsInLibrary(id), _settings.HidesOriginals(id), _settings.DescriptionOf(id), now, warnings.Count == 0 ? null : string.Join(" ", warnings), _settings.SortNameOf(id), poster, backdrop, true, _settings.VersionOf(id), _settings.Problem);
    }

    // The item a stored artwork source currently resolves to (series and movies only, and only when it resolves unambiguously), or null.
    private Guid? ItemOfSource(FranchiseDocument doc, Guid? sourceId)
        => sourceId is { } sid && doc.Sources.FirstOrDefault(x => x.Id == sid && x.Ref.Kind != MediaKind.Episode) is { } source && _resolver.Resolve(source.Ref) is { Status: ResolutionStatus.Resolved, Item: { } item } ? item.Id : null;

    // The stable source an administrator's chosen item stands for. Only series and movie members that resolve unambiguously qualify.
    private static Guid? SourceForItem(FranchiseDocument doc, ReferenceResolver resolver, Guid item, out string? error)
    {
        error = null;
        var matches = doc.Sources.Where(x => resolver.Resolve(x.Ref) is { Status: ResolutionStatus.Resolved, Item: { } found } && found.Id == item).ToList();
        if (matches.Count == 0) { error = $"Item {item:N} is not a resolved member of this franchise."; return null; }
        if (matches.All(x => x.Ref.Kind == MediaKind.Episode)) { error = "Only a series or a movie can supply artwork, not an episode."; return null; }
        return matches.First(x => x.Ref.Kind != MediaKind.Episode).Id;
    }

    /// <summary>
    /// Changes how the franchise is presented. The whole request is validated first; if anything is invalid nothing is changed, and the settings
    /// are written once. Send the ETag from the last read as If-Match: a stale one gets 412. Stored outside the franchise document, so its revision and ETag do not change.
    /// </summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">New state.</param>
    /// <param name="ifMatch">Version from the last read (optional for older clients, which then overwrite).</param>
    /// <returns>The settings.</returns>
    [HttpPut("{id}/Presentation")]
    public async Task<ActionResult<PresentationSetting>> SetPresentation(Guid id, [FromBody] PresentationSetting request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
    {
        if (await _store.GetAsync(id).ConfigureAwait(false) is not { } stored) { return NotFound(); }
        FranchiseArtwork? artwork = null;
        if (request.ArtworkChosen)
        {
            Guid? poster = null, backdrop = null;
            if (request.PosterItemId is { } p) { poster = SourceForItem(stored.Document, _resolver, p, out var error); if (error is not null) { return BadRequest(error); } }
            if (request.BackdropItemId is { } b) { backdrop = SourceForItem(stored.Document, _resolver, b, out var error); if (error is not null) { return BadRequest(error); } }
            artwork = new FranchiseArtwork(poster, backdrop);
        }

        List<DisplayLibrary>? chosen = null;
        if (request.DisplayLibraryIds is { } libraries)
        {
            var all = _library.AllLibraries();
            chosen = [];
            foreach (var l in libraries.Where(l => l != Guid.Empty).Distinct())
            {
                if (all.FirstOrDefault(x => x.Id == l) is not { } found) { return BadRequest($"Library {l:N} does not exist."); }
                chosen.Add(new DisplayLibrary(found.Id, found.Name, found.Locations));
            }
        }

        _settings.Apply(id, new PresentationChange(request.ShowInLibrary, request.HideOriginals, request.Description, request.SortName, chosen, artwork), ifMatch);
        return Versioned(PresentationOf(stored.Document));
    }

    /// <summary>Reads settings.json again after an administrator repaired or moved it. Changes nothing on disk.</summary>
    /// <returns>The problem that remains, or null.</returns>
    [HttpPost("Settings/Recheck")]
    public ActionResult<SettingsStatus> RecheckSettings() => new SettingsStatus(_settings.Recheck());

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

    /// <summary>
    /// Everything the administrator navigation shows for every franchise (counts, status, thumbnail, placement) in one request, so the
    /// workspace needs no request per franchise. Read-only; counts come from the stored sources and their resolution.
    /// </summary>
    /// <returns>One summary per franchise, in name order.</returns>
    [HttpGet("Summaries")]
    public async Task<ActionResult<IReadOnlyList<FranchiseNavSummary>>> Summaries()
    {
        var found = new List<FranchiseNavSummary>();
        foreach (var f in (await _store.ListAsync().ConfigureAwait(false)).OrderBy(x => x.Document.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Document.Id))
        {
            var doc = f.Document;
            var resolved = doc.Sources.Select(x => (Source: x, Result: _resolver.Resolve(x.Ref))).ToList();
            var missing = resolved.Count(r => r.Result.Status == ResolutionStatus.Missing);
            var unresolved = resolved.Count(r => r.Result.Status != ResolutionStatus.Resolved);
            var members = resolved.Where(r => r.Result.Item is not null).Select(r => r.Result.Item!.Id).ToList();
            var art = _settings.ArtworkOf(doc.Id);
            Guid? chosenItem = resolved.FirstOrDefault(r => r.Source.Id == art.PosterSourceId && r.Source.Ref.Kind != MediaKind.Episode && r.Result.Status == ResolutionStatus.Resolved).Result?.Item?.Id;
            Guid? image = chosenItem is { } chosen && _library.HasPrimaryImage(chosen) ? chosen
                : doc.CollectionId is { } box && _library.HasPrimaryImage(box) ? box
                : members.Cast<Guid?>().FirstOrDefault(m => _library.HasPrimaryImage(m!.Value));
            found.Add(new FranchiseNavSummary(
                doc.Id,
                doc.Name,
                f.ETag,
                doc.CollectionId,
                doc.Sources.Count,
                doc.Sources.Count(x => x.Ref.Kind == MediaKind.Series),
                doc.Sources.Count(x => x.Ref.Kind == MediaKind.Movie),
                doc.Sources.Count(x => x.Ref.Kind == MediaKind.Episode),
                doc.Views.Count,
                unresolved,
                missing,
                missing > 0 ? "bad" : unresolved > 0 ? "warn" : "ok",
                image,
                _settings.ShowsInLibrary(doc.Id),
                _settings.HidesOriginals(doc.Id),
                _settings.DisplayLibrariesOf(doc.Id).Select(l => l.Id).ToList(),
                _settings.SortNameOf(doc.Id)));
        }

        return found;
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
        try
        {
            _settings.Forget(id); // the franchise is gone; its presentation settings go with it
        }
        catch (Exception ex) when (ex is FranchiseException or IOException)
        {
            // The deletion succeeded; leftover settings are harmless and an unreadable settings file must not be touched.
        }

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
        Response.Headers.ETag = stored.ETag;
        return _describer.Describe(stored, CanSee);
    }
}
