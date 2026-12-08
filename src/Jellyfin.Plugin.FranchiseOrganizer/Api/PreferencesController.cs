using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>A user's saved viewing choice for a franchise, with what became of it.</summary>
/// <param name="ViewId">Saved viewing order, if it still exists and the user may use it.</param>
/// <param name="Mode">Saved mode, if any.</param>
/// <param name="Updated">When it was saved.</param>
/// <param name="Stale">True if a viewing order was saved but no longer exists (deleted); it is ignored until the user chooses again or resets.</param>
/// <param name="Rev">Revision of the saved choice, counted by the server. A write or a reset must name the revision it is based on (ifRev).</param>
/// <param name="Layouts">The layout ("list" or "grid") saved for each viewing mode; a mode that is not listed uses the default. Null when none is saved.</param>
/// <param name="Entries">The entry the inline episode browser showed last, per viewing mode. Null when none is saved.</param>
public record PreferenceDto(Guid? ViewId, string? Mode, DateTime? Updated, bool Stale, long Rev = 0, Dictionary<string, string>? Layouts = null, Dictionary<string, string>? Entries = null);

/// <summary>Request to save a choice. A field left out keeps its saved value.</summary>
/// <param name="ViewId">Viewing order.</param>
/// <param name="Mode">flat, grouped, manual or chronological.</param>
/// <param name="Layouts">Layout per viewing mode to change ("list" or "grid"); modes not named keep their saved layout.</param>
/// <param name="Entries">Inline browser entry per viewing mode to change; modes not named keep theirs.</param>
/// <param name="IfRev">The revision the client last saw (from a read or from its own last write). Required. When it is not the current one, nothing is written and the answer is 409 with the current state.</param>
public record PreferenceRequest(Guid? ViewId, string? Mode, long? IfRev = null, Dictionary<string, string>? Layouts = null, Dictionary<string, string>? Entries = null);

/// <summary>
/// The signed-in user's own viewing preferences. The user is taken from the authentication context only, never from the request, so nobody can
/// read or change another user's choices. Not available to API keys (they have no user).
/// </summary>
[ApiController]
[Authorize]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Preferences/{franchiseId}")]
[Produces("application/json")]
public class PreferencesController : ControllerBase
{
    private readonly UserPreferenceStore _store;
    private readonly ViewBrowser _browser;

    /// <summary>Initializes a new instance of the <see cref="PreferencesController"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="browser">Browser (to check the franchise and its orders as this user).</param>
    public PreferencesController(UserPreferenceStore store, ViewBrowser browser)
    {
        _store = store;
        _browser = browser;
    }

    /// <summary>The user's saved choice for a franchise.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The choice (empty if none).</returns>
    [HttpGet]
    public async Task<ActionResult<PreferenceDto>> Get(Guid franchiseId)
    {
        var user = User_();
        var views = await _browser.ViewsAsync(user, franchiseId).ConfigureAwait(false);
        var every = await _browser.ViewsAsync(user, franchiseId, includeHidden: true).ConfigureAwait(false);
        return Describe(_store.State(user, franchiseId), views, every);
    }

    /// <summary>Saves the user's choice (only what is sent), if it is based on the current revision.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="request">Choice and the revision it is based on.</param>
    /// <returns>The choice after the change; 409 with the current choice when the revision is not the current one (nothing was written).</returns>
    [HttpPut]
    public async Task<ActionResult<PreferenceDto>> Put(Guid franchiseId, [FromBody] PreferenceRequest request)
    {
        var user = User_();
        var views = await _browser.ViewsAsync(user, franchiseId).ConfigureAwait(false);
        var every = await _browser.ViewsAsync(user, franchiseId, includeHidden: true).ConfigureAwait(false);
        var ifRev = request.IfRev ?? throw new FranchiseException(FranchiseError.PreconditionRequired, "Send ifRev: the revision this choice is based on (from the last read).");
        if (request.ViewId is { } view && views.All(v => v.Id != view)) { throw new FranchiseException(FranchiseError.Invalid, "That viewing order does not exist."); }
        if (request.ViewId is null && request.Mode is null && request.Layouts is not { Count: > 0 } && request.Entries is not { Count: > 0 }) { throw new FranchiseException(FranchiseError.Invalid, "Send a viewId, a mode, layouts or any of them."); }
        return Answer(_store.Set(user, franchiseId, request.ViewId, request.Mode, ifRev, DateTime.UtcNow, request.Layouts, request.Entries), views, every);
    }

    /// <summary>Forgets the user's choice ("Reset saved view"), if it is based on the current revision.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="ifRev">The revision the client last saw. Required.</param>
    /// <returns>The state after the reset; 409 with the current state when the revision is not the current one (nothing was changed).</returns>
    [HttpDelete]
    public async Task<ActionResult<PreferenceDto>> Delete(Guid franchiseId, [FromQuery] long? ifRev = null)
    {
        var user = User_();
        var views = await _browser.ViewsAsync(user, franchiseId).ConfigureAwait(false);
        var every = await _browser.ViewsAsync(user, franchiseId, includeHidden: true).ConfigureAwait(false);
        var rev = ifRev ?? throw new FranchiseException(FranchiseError.PreconditionRequired, "Send ifRev: the revision this reset is based on (from the last read).");
        return Answer(_store.Clear(user, franchiseId, rev, DateTime.UtcNow), views, every);
    }

    private ActionResult<PreferenceDto> Answer(PreferenceWrite write, IReadOnlyList<ViewSummary> views, IReadOnlyList<ViewSummary> every)
    {
        var dto = Describe(write.Current, views, every);
        return write.Applied ? dto : Conflict(dto);
    }

    // A remembered order that an administrator has hidden is neither offered nor forgotten: it is simply not reported (users fall back to the default) and
    // is remembered again if the order is shown again. Only an order that no longer exists is stale.
    private static PreferenceDto Describe(ViewingPreference? saved, IReadOnlyList<ViewSummary> views, IReadOnlyList<ViewSummary> every)
    {
        if (saved is null || !saved.HasChoice) { return new PreferenceDto(null, null, null, false, saved?.Rev ?? 0); }
        var exists = saved.ViewId is { } id && views.Any(v => v.Id == id);
        var kept = saved.ViewId is { } hid && every.Any(v => v.Id == hid);
        return new PreferenceDto(exists ? saved.ViewId : null, saved.Mode, saved.Updated, saved.ViewId is not null && !kept, saved.Rev, saved.Layouts is { Count: > 0 } ? saved.Layouts : null, saved.Entries is { Count: > 0 } ? saved.Entries : null);
    }

    private Guid User_() => ApiRequest.UserId(User) ?? throw new FranchiseException(FranchiseError.Invalid, "Preferences belong to a signed-in user; an API key has none.");
}
