using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>A date diagnostics request: an optional draft (date corrections are setEntryOverride operations), the view, and the filter and page.</summary>
/// <param name="Operations">The draft, applied in order to the franchise as stored now; empty for the stored franchise.</param>
/// <param name="ViewId">The viewing order; the first if omitted.</param>
/// <param name="Filter">See <see cref="DateQuery.Filter"/>.</param>
/// <param name="Search">See <see cref="DateQuery.Search"/>.</param>
/// <param name="SeriesId">Only this series.</param>
/// <param name="Season">Only this season of that series.</param>
/// <param name="StartIndex">Offset into the filtered list.</param>
/// <param name="Limit">Page size (at most 200).</param>
/// <param name="BaseETag">The ETag the draft was made against.</param>
public record DateRequest(IReadOnlyList<DraftOperation>? Operations, Guid? ViewId = null, string? Filter = null, string? Search = null, Guid? SeriesId = null, int? Season = null,
    int StartIndex = 0, int Limit = 50, string? BaseETag = null);

/// <summary>Date diagnostics of a viewing order, before and after a draft.</summary>
/// <param name="ETag">ETag of the franchise as stored now.</param>
/// <param name="Revision">Its revision.</param>
/// <param name="Stale">True if BaseETag was sent and differs.</param>
/// <param name="ViewId">The view reported.</param>
/// <param name="Failures">Draft operations that could not be applied (the report shows the draft up to the first).</param>
/// <param name="Invalid">Why the draft's result is not valid, or null.</param>
/// <param name="Report">Counts, series, the page and every match.</param>
public record DateResponse(string ETag, long Revision, bool Stale, Guid ViewId, IReadOnlyList<DraftFailure> Failures, string? Invalid, DateReport Report);

/// <summary>
/// Date diagnostics and the preview of date corrections (Phase 9.4.2). Reads only: nothing is written, no metadata is refreshed, no media or NFO is touched. Corrections
/// are saved with the existing draft Save (FranchiseOrganizer/Admin/Franchises/{id}/Draft) as setEntryOverride operations, atomically and with If-Match. Administrators only;
/// the administrator's own library access applies. Responses carry bare file names, never directories.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Admin/Franchises/{id}/Dates")]
[Produces("application/json")]
public class AdminDatesController : ControllerBase
{
    // Each request builds a whole timeline (twice with a draft): only a few at a time.
    private static readonly SemaphoreSlim Gate = new(2, 2);

    private readonly FranchiseStore _store;
    private readonly DraftService _draft;
    private readonly DateDiagnostics _dates;
    private readonly IUserLibrary _library;

    /// <summary>Initializes a new instance of the <see cref="AdminDatesController"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="draft">Draft service.</param>
    /// <param name="dates">Date diagnostics.</param>
    /// <param name="library">User-scoped library.</param>
    public AdminDatesController(FranchiseStore store, DraftService draft, DateDiagnostics dates, IUserLibrary library)
    {
        _store = store;
        _draft = draft;
        _dates = dates;
        _library = library;
    }

    /// <summary>Diagnostics of the stored franchise, or of a draft compared with it. Writes nothing.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">Draft, view, filter and page.</param>
    /// <returns>The report.</returns>
    [HttpPost]
    [BodySizeGuard(1_048_576)]
    public async Task<ActionResult<DateResponse>> Report(Guid id, [FromBody] DateRequest request)
    {
        var operations = request.Operations ?? [];
        if (operations.Count > DraftService.MaxOperations) { throw new FranchiseException(FranchiseError.Invalid, $"A draft holds at most {DraftService.MaxOperations} operations; save, then continue."); }
        if (request.Limit is < 1 or > DateDiagnostics.MaxLimit || request.StartIndex < 0) { throw new FranchiseException(FranchiseError.Invalid, $"limit must be 1 to {DateDiagnostics.MaxLimit} and startIndex at least 0."); }
        var user = ApiRequest.UserId(User) ?? throw new FranchiseException(FranchiseError.Invalid, "Date diagnostics need a signed-in administrator (an API key has no library view).");
        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false)) { throw new FranchiseException(FranchiseError.Busy, "Too many date reports are running; try again in a moment."); }
        try
        {
            var stored = await _store.GetAsync(id).ConfigureAwait(false) ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");
            var applied = operations.Count == 0 ? new DraftApplied(stored.Document, [], null) : _draft.Apply(stored.Document, operations, item => _library.CanSee(user, item), false);
            var draft = applied.Invalid is null ? applied.Document : stored.Document;
            var viewId = request.ViewId ?? stored.Document.Views[0].Id;
            var report = _dates.Report(user, stored.Document, draft, viewId, new DateQuery(request.Filter, request.Search, request.SeriesId, request.Season, request.StartIndex, request.Limit));
            var stale = request.BaseETag is not null && !string.Equals(request.BaseETag, stored.ETag, StringComparison.Ordinal);
            return new DateResponse(stored.ETag, stored.Document.Revision, stale, viewId, applied.Failures, applied.Invalid, report);
        }
        finally
        {
            Gate.Release();
        }
    }
}
