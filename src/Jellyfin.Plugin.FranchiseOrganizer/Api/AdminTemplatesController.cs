using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Preview request.</summary>
/// <param name="Template">The template (the file's JSON).</param>
/// <param name="Mode">Where it would go.</param>
/// <param name="FranchiseId">The franchise to replace or add to.</param>
public record TemplatePreviewRequest(JsonElement Template, TemplateTarget Mode = TemplateTarget.New, Guid? FranchiseId = null);

/// <summary>Apply request.</summary>
/// <param name="Template">The template (the file's JSON). Checked and matched again; the preview is not trusted.</param>
/// <param name="Mode">Where it goes.</param>
/// <param name="FranchiseId">The franchise to replace or add to.</param>
/// <param name="Name">New: the franchise's name (default: the template's). Replace: a new name (default: unchanged).</param>
/// <param name="Choices">The administrator's choices by title.</param>
/// <param name="Confirm">Replace: the franchise's current name, typed by the administrator.</param>
public record TemplateApplyRequest(JsonElement Template, TemplateTarget Mode, Guid? FranchiseId, string? Name, IReadOnlyList<TemplateChoice>? Choices, string? Confirm);

/// <summary>Result of applying a template.</summary>
/// <param name="FranchiseId">The franchise written.</param>
/// <param name="Name">Its name.</param>
/// <param name="Before">Replace and Add: the revision before (for Undo).</param>
/// <param name="Applied">The revision written.</param>
/// <param name="Projection">Collection sync.</param>
public record TemplateApplyResult(Guid FranchiseId, string Name, long? Before, long Applied, ProjectionResult Projection);

/// <summary>Undo request.</summary>
/// <param name="FranchiseId">Franchise.</param>
/// <param name="Before">The revision to go back to.</param>
/// <param name="Applied">The revision the template wrote.</param>
public record TemplateUndoRequest(Guid FranchiseId, long Before, long Applied);

/// <summary>Franchise templates (D-053): save, preview, apply, undo, and the community collection.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Admin/Templates")]
[Produces("application/json")]
public class AdminTemplatesController : ControllerBase
{
    private const int MaxRequest = TemplateReader.MaxBytes * 2;
    private readonly FranchiseStore _store;
    private readonly TemplateService _templates;
    private readonly CommunityTemplates _community;
    private readonly CollectionProjector _projector;
    private readonly IUserLibrary _library;
    private readonly FranchiseSettings _settings;
    private readonly CollectionMetadataService? _metadata;

    /// <summary>Initializes a new instance of the <see cref="AdminTemplatesController"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="templates">Templates.</param>
    /// <param name="community">Community collection.</param>
    /// <param name="projector">Projector.</param>
    /// <param name="library">User-scoped library.</param>
    /// <param name="settings">Presentation settings.</param>
    /// <param name="metadata">Collection metadata (automatic TMDB match for new franchises, when turned on).</param>
    public AdminTemplatesController(FranchiseStore store, TemplateService templates, CommunityTemplates community, CollectionProjector projector, IUserLibrary library, FranchiseSettings settings, CollectionMetadataService? metadata = null)
    {
        _metadata = metadata;
        _store = store;
        _templates = templates;
        _community = community;
        _projector = projector;
        _library = library;
        _settings = settings;
    }

    /// <summary>Makes a template from a franchise: no item IDs, paths, artwork or settings.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>The template and what to check before sharing it.</returns>
    [HttpGet("Export/{id}")]
    public async Task<ActionResult<TemplateExport>> Export(Guid id)
        => TemplateService.Export((await Require(id).ConfigureAwait(false)).Document);

    /// <summary>Checks a template and matches its titles in this library. Writes nothing.</summary>
    /// <param name="request">Request.</param>
    /// <returns>The preview.</returns>
    [HttpPost("Preview")]
    [RequestSizeLimit(MaxRequest)]
    public async Task<ActionResult<TemplatePreview>> Preview([FromBody] TemplatePreviewRequest request)
    {
        var template = Read(request.Template);
        StoredFranchise? target = null;
        if (request.Mode != TemplateTarget.New)
        {
            target = await Require(request.FranchiseId ?? throw Invalid("Choose the franchise to replace or add to.")).ConfigureAwait(false);
        }

        return _templates.Preview(template, CanSee, target is null ? null : (target.Document, target.ETag), request.Mode);
    }

    /// <summary>Writes what a template describes: a new franchise, or, with If-Match, onto an existing one.</summary>
    /// <param name="request">Request.</param>
    /// <param name="ifMatch">Replace and Add: the version the preview showed.</param>
    /// <returns>The result.</returns>
    [HttpPost("Apply")]
    [RequestSizeLimit(MaxRequest)]
    public async Task<ActionResult<TemplateApplyResult>> Apply([FromBody] TemplateApplyRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
    {
        var template = Read(request.Template);
        if (!Enum.IsDefined(request.Mode)) { throw Invalid("Choose where the template goes."); }
        if (request.Name is { } name && !DocumentValidator.ValidName(name.Trim())) { throw Invalid($"A name of 1 to {DocumentValidator.MaxNameLength} characters is required."); }

        StoredFranchise written;
        long? before = null;
        if (request.Mode == TemplateTarget.New)
        {
            var document = _templates.Build(template, request.Choices, CanSee, TemplateTarget.New, null, request.Name);
            written = await _store.CreateAsync(document).ConfigureAwait(false);
            _settings.ApplyNewFranchiseDefaults(written.Document.Id);
        }
        else
        {
            var id = request.FranchiseId ?? throw Invalid("Choose the franchise to replace or add to.");
            written = await _store.UpdateAsync(id, ifMatch, current =>
            {
                if (request.Mode == TemplateTarget.Replace && !string.Equals(request.Confirm?.Trim(), current.Name.Trim(), StringComparison.Ordinal))
                {
                    throw Invalid($"Type the franchise's name, “{current.Name}”, to confirm replacing it.");
                }

                before = current.Revision;
                return _templates.Build(template, request.Choices, CanSee, request.Mode, current, request.Mode == TemplateTarget.Replace ? request.Name : null);
            }).ConfigureAwait(false);
        }

        var projection = await _projector.SyncAsync(written.Document.Id).ConfigureAwait(false);
        if (request.Mode == TemplateTarget.New && _metadata is not null) { await _metadata.MatchNewFranchiseAsync(written.Document.Id, _settings).ConfigureAwait(false); }
        return new TemplateApplyResult(written.Document.Id, written.Document.Name, before, written.Document.Revision, projection);
    }

    /// <summary>Undoes Replace or Add while the franchise is unchanged since.</summary>
    /// <param name="request">Request.</param>
    /// <returns>Collection sync.</returns>
    [HttpPost("Undo")]
    public async Task<ActionResult<ProjectionResult>> Undo([FromBody] TemplateUndoRequest request)
    {
        await _store.RevertAsync(request.FranchiseId, request.Before, request.Applied).ConfigureAwait(false);
        return await _projector.SyncAsync(request.FranchiseId).ConfigureAwait(false);
    }

    /// <summary>Lists the approved community templates (read from GitHub; nothing about this server is sent).</summary>
    /// <param name="refresh">Ignore the 10-minute cache.</param>
    /// <returns>The listing.</returns>
    [HttpGet("Community")]
    public async Task<ActionResult<CommunityListing>> Community([FromQuery] bool refresh = false)
        => await _community.ListAsync(refresh, HttpContext.RequestAborted).ConfigureAwait(false);

    /// <summary>Downloads one approved community template, checked against the index and the format.</summary>
    /// <param name="slug">Template.</param>
    /// <returns>The template file.</returns>
    [HttpGet("Community/{slug}")]
    public async Task<ContentResult> CommunityTemplate(string slug)
        => Content(await _community.GetAsync(slug, HttpContext.RequestAborted).ConfigureAwait(false), "application/json");

    private static FranchiseTemplate Read(JsonElement element)
        => element.ValueKind == JsonValueKind.Object ? TemplateReader.Parse(element.GetRawText()) : throw Invalid("The request carries no template.");

    private bool CanSee(Guid itemId) => ApiRequest.UserId(User) is not { } user || _library.CanSee(user, itemId);

    private async Task<StoredFranchise> Require(Guid id)
        => await _store.GetAsync(id).ConfigureAwait(false) ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");

    private static FranchiseException Invalid(string message) => new(FranchiseError.Invalid, message);
}
