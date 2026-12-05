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
public record PreferenceDto(Guid? ViewId, string? Mode, DateTime? Updated, bool Stale);

/// <summary>Request to save a choice. A field left out keeps its saved value.</summary>
/// <param name="ViewId">Viewing order.</param>
/// <param name="Mode">flat, grouped, manual or chronological.</param>
/// <param name="Seq">Client sequence number (milliseconds since 1970 at the moment of the choice); lets the server drop an older choice that arrives late.</param>
public record PreferenceRequest(Guid? ViewId, string? Mode, long? Seq = null);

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
        return Describe(_store.Get(user, franchiseId), views);
    }

    /// <summary>Saves the user's choice (only what is sent).</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="request">Choice.</param>
    /// <returns>The choice after the change.</returns>
    [HttpPut]
    public async Task<ActionResult<PreferenceDto>> Put(Guid franchiseId, [FromBody] PreferenceRequest request)
    {
        var user = User_();
        var views = await _browser.ViewsAsync(user, franchiseId).ConfigureAwait(false);
        if (request.ViewId is { } view && views.All(v => v.Id != view)) { throw new FranchiseException(FranchiseError.Invalid, "That viewing order does not exist."); }
        if (request.ViewId is null && request.Mode is null) { throw new FranchiseException(FranchiseError.Invalid, "Send a viewId, a mode or both."); }
        return Describe(_store.Set(user, franchiseId, request.ViewId, request.Mode, DateTime.UtcNow, Math.Max(0, request.Seq ?? 0)), views);
    }

    /// <summary>Forgets the user's choice ("Reset saved view").</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>No content.</returns>
    [HttpDelete]
    public ActionResult Delete(Guid franchiseId)
    {
        _store.Clear(User_(), franchiseId);
        return NoContent();
    }

    private static PreferenceDto Describe(ViewingPreference? saved, IReadOnlyList<ViewSummary> views)
    {
        if (saved is null) { return new PreferenceDto(null, null, null, false); }
        var exists = saved.ViewId is { } id && views.Any(v => v.Id == id);
        return new PreferenceDto(exists ? saved.ViewId : null, saved.Mode, saved.Updated, saved.ViewId is not null && !exists);
    }

    private Guid User_() => ApiRequest.UserId(User) ?? throw new FranchiseException(FranchiseError.Invalid, "Preferences belong to a signed-in user; an API key has none.");
}
