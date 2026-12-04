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

    /// <summary>Initializes a new instance of the <see cref="WebController"/> class.</summary>
    /// <param name="hidden">Hidden members.</param>
    /// <param name="entries">Library entries.</param>
    public WebController(HiddenMembers hidden, LibraryEntries entries)
    {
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
    private static readonly HashSet<string> Files = ["main.js", "browser.js", "editor.js", "workspace.js", "library.js", "dom.js", "order.js", "routes.js", "franchise.css"];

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
