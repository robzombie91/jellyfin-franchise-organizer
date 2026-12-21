using Jellyfin.Plugin.FranchiseOrganizer.Hiding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Data only the web client needs.</summary>
[ApiController]
[Authorize]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer")]
public class WebController : ControllerBase
{
    private readonly HiddenMembers _hidden;
    private readonly LibraryEntries _entries;
    private readonly Storage.FranchiseSettings _settings;

    /// <summary>Initializes a new instance of the <see cref="WebController"/> class.</summary>
    /// <param name="hidden">Hidden members.</param>
    /// <param name="entries">Library entries.</param>
    /// <param name="settings">Presentation settings (and the uploaded artwork they refer to).</param>
    public WebController(HiddenMembers hidden, LibraryEntries entries, Storage.FranchiseSettings settings)
    {
        _settings = settings;
        _hidden = hidden;
        _entries = entries;
    }

    /// <summary>
    /// Items the calling user's library listings may replace with a franchise (franchises with hiding on and a usable
    /// replacement). Client-side presentation data only: it changes nothing on the server.
    /// </summary>
    /// <returns>The replacements.</returns>
    [HttpGet("HiddenMembers")]
    public async Task<ActionResult<HiddenMembersResult>> HiddenMembers()
        => ApiRequest.UserId(User) is not { } user ? Forbid() : await _hidden.ForUserAsync(user).ConfigureAwait(false);
    /// <summary>Artwork sources, description and visible members for the franchise page. 404 if the user cannot be shown the franchise.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>The information.</returns>
    [HttpGet("PageInfo/{id}")]
    public async Task<ActionResult<FranchisePageInfo>> PageInfo(Guid id)
        => ApiRequest.UserId(User) is not { } user ? Forbid() : await _entries.PageInfoAsync(user, id).ConfigureAwait(false) is { } info ? info : NotFound();

    /// <summary>
    /// The uploaded poster or backdrop of a franchise. Authenticated like every other route (the web client appends the user's own token, as it does for streams), and
    /// only for a user who can be shown the franchise, so it exposes nothing the franchise page does not. Served with its fixed image type and nosniff.
    /// </summary>
    /// <param name="id">Franchise.</param>
    /// <param name="slot">poster or backdrop.</param>
    /// <returns>The image, or 404 (no such image, not visible to this user, or the file is missing or unreadable: callers fall back to automatic artwork).</returns>
    [HttpGet("Artwork/{id}/{slot}")]
    public async Task<IActionResult> Artwork(Guid id, string slot)
    {
        if (ApiRequest.UserId(User) is not { } user) { return Forbid(); }
        if (!Enum.TryParse<Storage.ArtworkSlot>(slot, true, out var which) || !Enum.IsDefined(which)) { return NotFound(); }
        if (await _entries.PageInfoAsync(user, id).ConfigureAwait(false) is null) { return NotFound(); }
        var art = _settings.ArtworkOf(id);
        if ((which == Storage.ArtworkSlot.Poster ? art.PosterCustom : art.BackdropCustom) is not { } image || _settings.Images.Open(id, image) is not { } stream) { return NotFound(); }
        Response.Headers.CacheControl = "private, max-age=31536000, immutable"; // the URL carries the content version
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox"; // if the image is ever opened as a page, nothing in it can run
        return File(stream, image.ContentType);
    }

    /// <summary>
    /// The franchise cards the calling user's library listings may show, per library, and which originals a card replaces.
    /// Client-side presentation data only: it changes nothing on the server.
    /// </summary>
    /// <returns>The entries.</returns>
    [HttpGet("LibraryEntries")]
    public async Task<ActionResult<LibraryEntriesResult>> Entries()
        => ApiRequest.UserId(User) is not { } user ? Forbid() : await _entries.ForUserAsync(user).ConfigureAwait(false);
}

/// <summary>
/// The web client's own files. The only anonymous route of the plugin, because a script tag cannot authenticate: the
/// files are static program text with no library data, and only the listed names are served.
/// </summary>
[ApiController]
[Route("FranchiseOrganizer/Client")]
public class ClientFilesController : ControllerBase
{
    private static readonly HashSet<string> Files = ["main.js", "browser.js", "editor.js", "workspace.js", "library.js", "dom.js", "order.js", "routes.js", "seasons.js", "episodes.js", "draft.js", "picker.js", "anchors.js", "dnd.js", "orders.js", "prefs.js", "navigate.js", "dates.js", "sorting.js", "templates.js", "collection.js", "admin.js", "adminkit.js", "layout.js", "settings.js", "newfranchise.js", "content.js", "franchise.css", "admin.css"];

    /// <summary>A script or stylesheet of the franchise browser.</summary>
    /// <param name="file">File name.</param>
    /// <returns>The file.</returns>
    [AllowAnonymous]
    [HttpGet("{file}")]
    public IActionResult Client(string file)
    {
        if (!Files.Contains(file)) { return NotFound(); }
        using var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream($"Jellyfin.Plugin.FranchiseOrganizer.Web.{file}");
        if (stream is null) { return NotFound(); }
        using var reader = new StreamReader(stream);
        Response.Headers.CacheControl = "no-cache";
        return Content(reader.ReadToEnd(), file.EndsWith(".css", StringComparison.Ordinal) ? "text/css" : "application/javascript");
    }
}
