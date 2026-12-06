using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>A draft of viewing-order edits: the operations, and what to show of the result.</summary>
/// <param name="Operations">The draft, applied in order to the franchise as stored now.</param>
/// <param name="ViewId">The view whose timeline to return; the first if omitted.</param>
/// <param name="Order">manual or chronological; the view's default if omitted.</param>
/// <param name="StartIndex">Offset into the timeline.</param>
/// <param name="Limit">Page size of the timeline.</param>
/// <param name="SkipInvalid">Skip operations that cannot be applied and report them, instead of stopping at the first.</param>
/// <param name="IncludeTimeline">Whether to build a timeline page (it is the costly part).</param>
/// <param name="BaseETag">The ETag the draft was made against; the answer says whether the franchise has changed since.</param>
public record DraftRequest(IReadOnlyList<DraftOperation>? Operations, Guid? ViewId = null, string? Order = null, int StartIndex = 0, int Limit = 50, bool SkipInvalid = false, bool IncludeTimeline = true, string? BaseETag = null);

/// <summary>What a draft would do, computed without saving anything.</summary>
/// <param name="ETag">ETag of the franchise as stored now (the one a Save must send).</param>
/// <param name="Revision">Revision of the franchise as stored now.</param>
/// <param name="Stale">True if <c>BaseETag</c> was sent and differs: someone saved since the draft was started.</param>
/// <param name="Valid">True if every operation applied, the result is valid and nothing blocks saving it.</param>
/// <param name="Problems">Errors (block Save) and warnings.</param>
/// <param name="Failures">Operations that could not be applied.</param>
/// <param name="Draft">The franchise as it would be after the operations that applied (sources, views, entries, overrides), as the editor reads it.</param>
/// <param name="Timeline">A page of the timeline of the chosen view of the result, by the same engine users get.</param>
public record DraftPreview(string ETag, long Revision, bool Stale, bool Valid, IReadOnlyList<DraftProblem> Problems, IReadOnlyList<DraftFailure> Failures, AdminFranchise Draft, Page<TimelineEntryDto>? Timeline);

/// <summary>
/// Keeps a draft request within the size limit and answers 413 when it is over, whether or not the client declared the size: a declared size is checked before anything is read;
/// a body with no declared size (chunked) is read here, up to the limit, and handed on from memory. Nothing is left to be cut off in the middle of model binding, where Jellyfin
/// would turn it into a 500 (or, depending on timing, an empty 200).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class BodySizeGuardAttribute : Attribute, IAsyncResourceFilter
{
    private readonly long _max;

    /// <summary>Initializes a new instance of the <see cref="BodySizeGuardAttribute"/> class.</summary>
    /// <param name="max">Largest body in bytes.</param>
    public BodySizeGuardAttribute(long max)
    {
        _max = max;
    }

    /// <inheritdoc />
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (request.ContentLength is { } declared)
        {
            if (declared > _max)
            {
                context.Result = TooLarge(_max);
                return;
            }

            var feature = context.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (feature is { IsReadOnly: false }) { feature.MaxRequestBodySize = _max; }
            await next().ConfigureAwait(false);
            return;
        }

        var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        try
        {
            int read;
            while ((read = await request.Body.ReadAsync(chunk, context.HttpContext.RequestAborted).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > _max)
                {
                    context.Result = TooLarge(_max);
                    return;
                }

                buffer.Write(chunk, 0, read);
            }
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            context.Result = TooLarge(_max);
            return;
        }

        buffer.Position = 0;
        request.Body = buffer;
        await next().ConfigureAwait(false);
    }

    private static ObjectResult TooLarge(long max)
        => new(new ProblemDetails { Status = StatusCodes.Status413PayloadTooLarge, Detail = $"A draft request is at most {max / 1024 / 1024} MiB; save, then continue." }) { StatusCode = StatusCodes.Status413PayloadTooLarge };
}

/// <summary>
/// Draft editing of viewing orders. Preview applies a draft in memory and returns the result, the problems and a page of the resulting timeline; nothing is written,
/// no collection is created, no playback record is touched. Save applies the same draft atomically, with If-Match. Administrators only.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Admin/Franchises/{id}/Draft")]
[Produces("application/json")]
public class AdminDraftController : ControllerBase
{
    // Previews rebuild a timeline: only a few at a time, so one administrator's rapid edits cannot starve the server.
    private static readonly SemaphoreSlim Gate = new(2, 2);
    private const int MaxBody = 1_048_576;

    private readonly FranchiseStore _store;
    private readonly DraftService _draft;
    private readonly DraftDiagnostics _diagnostics;
    private readonly ViewBrowser _browser;
    private readonly CollectionProjector _projector;
    private readonly AdminDescriber _describer;
    private readonly IUserLibrary _library;

    /// <summary>Initializes a new instance of the <see cref="AdminDraftController"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="draft">Draft service.</param>
    /// <param name="diagnostics">Diagnostics.</param>
    /// <param name="browser">Browser (timeline engine).</param>
    /// <param name="projector">Projector.</param>
    /// <param name="describer">Describer.</param>
    /// <param name="library">User-scoped library.</param>
    public AdminDraftController(FranchiseStore store, DraftService draft, DraftDiagnostics diagnostics, ViewBrowser browser, CollectionProjector projector, AdminDescriber describer, IUserLibrary library)
    {
        _store = store;
        _draft = draft;
        _diagnostics = diagnostics;
        _browser = browser;
        _projector = projector;
        _describer = describer;
        _library = library;
    }

    /// <summary>Applies a draft in memory and returns what it would do. Writes nothing.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">The draft.</param>
    /// <returns>The preview.</returns>
    [HttpPost("Preview")]
    [BodySizeGuard(MaxBody)]
    public async Task<ActionResult<DraftPreview>> Preview(Guid id, [FromBody] DraftRequest request)
    {
        var operations = Checked(request);
        ApiRequest.CheckPaging(request.StartIndex, request.Limit);
        var order = Order(request.Order);
        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false)) { throw new FranchiseException(FranchiseError.Busy, "Too many previews are running; try again in a moment."); }
        try
        {
            var stored = await _store.GetAsync(id).ConfigureAwait(false) ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");
            var applied = _draft.Apply(stored.Document, operations, CanSee, request.SkipInvalid);
            var problems = applied.Failures.Select(f => new DraftProblem("error", "OperationFailed", $"Change {f.Index + 1} ({f.Op}) cannot be applied: {f.Message}")).ToList();
            if (applied.Invalid is { } invalid) { problems.Add(new DraftProblem("error", "DocumentInvalid", $"The result is not valid: {invalid}.")); }

            var user = ApiRequest.UserId(User);
            Page<TimelineEntryDto>? timeline = null;
            if (applied.Invalid is null)
            {
                try { problems.AddRange(_diagnostics.Analyze(user, applied.Document)); }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException) { /* diagnostics are advisory; a failure here must not hide the preview */ }
                if (request.IncludeTimeline && user is { } viewer)
                {
                    var view = applied.Document.Views.FirstOrDefault(v => v.Id == request.ViewId) ?? applied.Document.Views[0];
                    timeline = _browser.PreviewTimeline(viewer, applied.Document, view, order, request.StartIndex, request.Limit);
                }
            }

            var valid = applied.Failures.Count == 0 && applied.Invalid is null && problems.All(p => p.Severity != "error");
            var stale = request.BaseETag is not null && !string.Equals(request.BaseETag, stored.ETag, StringComparison.Ordinal);
            return new DraftPreview(stored.ETag, stored.Document.Revision, stale, valid, problems, applied.Failures, _describer.Describe(new StoredFranchise(applied.Document, stored.ETag), CanSee), timeline);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Saves a draft: every operation, or none. Needs If-Match; a stale one answers 412 and nothing changes.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">The draft.</param>
    /// <param name="ifMatch">ETag from the last read.</param>
    /// <returns>The franchise after the write.</returns>
    [HttpPost]
    [BodySizeGuard(MaxBody)]
    public async Task<ActionResult<WriteResult>> Save(Guid id, [FromBody] DraftRequest request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
    {
        var operations = Checked(request);
        if (operations.Count == 0)
        {
            var current = await _store.GetAsync(id).ConfigureAwait(false) ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");
            Response.Headers.ETag = current.ETag;
            return new WriteResult(_describer.Describe(current, CanSee), await _projector.SyncAsync(id).ConfigureAwait(false));
        }

        await _store.UpdateAsync(id, ifMatch, doc =>
        {
            var applied = _draft.Apply(doc, operations, CanSee, false);
            if (applied.Failures.Count > 0) { throw new FranchiseException(FranchiseError.Invalid, $"Change {applied.Failures[0].Index + 1} ({applied.Failures[0].Op}) cannot be applied: {applied.Failures[0].Message} Nothing was saved."); }
            if (applied.Invalid is { } invalid) { throw new FranchiseException(FranchiseError.Invalid, $"The result is not valid: {invalid}. Nothing was saved."); }
            return applied.Document;
        }).ConfigureAwait(false);

        var projection = await _projector.SyncAsync(id).ConfigureAwait(false);
        var stored = await _store.GetAsync(id).ConfigureAwait(false) ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");
        Response.Headers.ETag = stored.ETag;
        return new WriteResult(_describer.Describe(stored, CanSee), projection);
    }

    private static IReadOnlyList<DraftOperation> Checked(DraftRequest? request)
    {
        var operations = request?.Operations ?? [];
        if (operations.Count > DraftService.MaxOperations) { throw new FranchiseException(FranchiseError.Invalid, $"A draft holds at most {DraftService.MaxOperations} operations; save, then continue."); }
        return operations;
    }

    private static TimelineOrder? Order(string? order) => order switch
    {
        null or "" => null,
        var o when o.Equals("manual", StringComparison.OrdinalIgnoreCase) => TimelineOrder.Manual,
        var o when o.Equals("chronological", StringComparison.OrdinalIgnoreCase) => TimelineOrder.Chronological,
        _ => throw new FranchiseException(FranchiseError.Invalid, "order must be manual or chronological.")
    };

    // API keys have no user and already hold full administrative access.
    private bool CanSee(Guid itemId) => ApiRequest.UserId(User) is not { } user || _library.CanSee(user, itemId);
}
