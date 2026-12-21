using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>The settings new franchises start with, as the administration page shows and sends them.</summary>
/// <param name="ShowInLibrary">Show the franchise card in library listings.</param>
/// <param name="HideOriginals">Hide the original entries (only with the card shown).</param>
/// <param name="DisplayLibraryIds">Libraries to show the card in; empty = automatic.</param>
/// <param name="HiddenModes">Viewing modes hidden on the franchise page (flat, grouped, manual, chronological).</param>
/// <param name="DefaultMode">The mode users start in; empty or null = automatic.</param>
/// <param name="InlineViewer">all, seasons or disabled.</param>
/// <param name="MatchCollection">Match the collection on TMDB automatically when most movies agree on one TMDB collection.</param>
public record DefaultsSetting(bool ShowInLibrary = true, bool HideOriginals = false, IReadOnlyList<Guid>? DisplayLibraryIds = null, IReadOnlyList<string>? HiddenModes = null, string? DefaultMode = null, string? InlineViewer = null, bool MatchCollection = false);

/// <summary>The plugin-wide settings.</summary>
/// <param name="Defaults">What new franchises start with.</param>
/// <param name="DefaultsVersion">Send back as If-Match when changing the defaults.</param>
/// <param name="CustomDefaults">Whether the administrator chose the defaults (false = built in).</param>
/// <param name="Warning">A problem with the defaults (for example a chosen library that no longer exists).</param>
/// <param name="ReconcileDelaySeconds">The quiet period before syncing after library changes.</param>
/// <param name="SettingsProblem">Why the settings file cannot be used, if it cannot.</param>
/// <param name="TvdbAvailable">Whether the TheTVDB plugin is installed and running.</param>
public record PluginSettings(DefaultsSetting Defaults, string DefaultsVersion, bool CustomDefaults, string? Warning, int ReconcileDelaySeconds, string? SettingsProblem, bool TvdbAvailable);

/// <summary>Applying the defaults to franchises that already exist.</summary>
/// <param name="Fields">The parts to apply: card, libraries, modes, viewer.</param>
/// <param name="Preview">Only report which franchises would change.</param>
public record ApplyDefaultsRequest(IReadOnlyList<string>? Fields, bool Preview = true);

/// <summary>A franchise whose settings differ from the defaults.</summary>
/// <param name="Id">Franchise.</param>
/// <param name="Name">Its name.</param>
/// <param name="Fields">The requested parts that differ.</param>
public record DefaultsDifference(Guid Id, string Name, IReadOnlyList<string> Fields);

/// <summary>The result of applying (or previewing) the defaults.</summary>
/// <param name="Franchises">Franchises that differ (before the change).</param>
/// <param name="Applied">Whether they were changed.</param>
/// <param name="Failed">Franchises that could not be changed.</param>
public record ApplyDefaultsResult(IReadOnlyList<DefaultsDifference> Franchises, bool Applied, IReadOnlyList<Guid> Failed);

/// <summary>The sync setting.</summary>
/// <param name="ReconcileDelaySeconds">Seconds, 1 to 3600.</param>
public record SyncSetting(int ReconcileDelaySeconds);

/// <summary>Plugin-wide settings: new franchise defaults and sync. Administrators only.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Admin/Settings")]
[Produces("application/json")]
public class AdminSettingsController : ControllerBase
{
    /// <summary>The names of the parts of the defaults, as the client sends them.</summary>
    public static readonly IReadOnlyDictionary<string, DefaultFields> FieldNames = new Dictionary<string, DefaultFields>(StringComparer.OrdinalIgnoreCase)
    {
        ["card"] = DefaultFields.LibraryCard,
        ["libraries"] = DefaultFields.DisplayLibraries,
        ["modes"] = DefaultFields.ViewingModes,
        ["viewer"] = DefaultFields.InlineViewer,
    };

    private readonly FranchiseSettings _settings;
    private readonly IUserLibrary _library;
    private readonly FranchiseStore _store;
    private readonly ICollectionMetadata? _metadata;

    /// <summary>Initializes a new instance of the <see cref="AdminSettingsController"/> class.</summary>
    /// <param name="settings">Settings.</param>
    /// <param name="library">Libraries.</param>
    /// <param name="store">Franchises.</param>
    /// <param name="metadata">Collection metadata (for whether TheTVDB is available).</param>
    public AdminSettingsController(FranchiseSettings settings, IUserLibrary library, FranchiseStore store, ICollectionMetadata? metadata = null)
    {
        _settings = settings;
        _library = library;
        _store = store;
        _metadata = metadata;
    }

    /// <summary>The plugin-wide settings. The ETag header is the defaults' version.</summary>
    /// <returns>The settings.</returns>
    [HttpGet]
    public ActionResult<PluginSettings> Get() => Current();

    /// <summary>Changes what new franchises start with. Existing franchises are not changed (see Defaults/Apply).</summary>
    /// <param name="request">The defaults; null fields take the built-in values.</param>
    /// <param name="ifMatch">The version last read.</param>
    /// <returns>The settings.</returns>
    [HttpPut("Defaults")]
    public ActionResult<PluginSettings> SetDefaults([FromBody] DefaultsSetting request, [FromHeader(Name = "If-Match")] string? ifMatch = null)
    {
        if (request is null) { return BadRequest("Send the defaults."); }
        var all = _library.AllLibraries();
        var chosen = new List<DisplayLibrary>();
        foreach (var id in (request.DisplayLibraryIds ?? []).Where(i => i != Guid.Empty).Distinct())
        {
            if (all.FirstOrDefault(l => l.Id == id) is not { } found) { return BadRequest($"Library {id:N} does not exist."); }
            chosen.Add(new DisplayLibrary(found.Id, found.Name, found.Locations));
        }

        _settings.SetDefaults(
            new NewFranchiseDefaults(request.ShowInLibrary, request.HideOriginals, chosen, request.HiddenModes ?? [], request.DefaultMode, request.InlineViewer ?? NewFranchiseDefaults.BuiltIn.InlineViewer, request.MatchCollection),
            ifMatch);
        return Current();
    }

    /// <summary>Restores the built-in defaults.</summary>
    /// <param name="ifMatch">The version last read.</param>
    /// <returns>The settings.</returns>
    [HttpDelete("Defaults")]
    public ActionResult<PluginSettings> ResetDefaults([FromHeader(Name = "If-Match")] string? ifMatch = null)
    {
        _settings.SetDefaults(null, ifMatch);
        return Current();
    }

    /// <summary>
    /// Previews or applies the defaults to every existing franchise. Only the parts asked for change; descriptions, sort names, artwork and viewing orders never do.
    /// </summary>
    /// <param name="request">The parts, and whether to only preview.</param>
    /// <returns>The franchises that differ.</returns>
    [HttpPost("Defaults/Apply")]
    public async Task<ActionResult<ApplyDefaultsResult>> ApplyDefaults([FromBody] ApplyDefaultsRequest request)
    {
        var fields = DefaultFields.None;
        foreach (var name in request?.Fields ?? [])
        {
            if (!FieldNames.TryGetValue(name ?? string.Empty, out var field)) { return BadRequest($"\"{name}\" is not a part of the defaults; use card, libraries, modes or viewer."); }
            fields |= field;
        }

        if (fields == DefaultFields.None) { return BadRequest("Choose at least one part of the defaults to apply."); }
        if (_settings.Problem is { } problem && request!.Preview is false) { throw new FranchiseException(FranchiseError.Conflict, problem); }

        var differences = new List<DefaultsDifference>();
        var failed = new List<Guid>();
        foreach (var f in (await _store.ListAsync().ConfigureAwait(false)).OrderBy(x => x.Document.Name, StringComparer.OrdinalIgnoreCase))
        {
            var differs = _settings.Differences(f.Document.Id, fields);
            if (differs == DefaultFields.None) { continue; }
            differences.Add(new DefaultsDifference(f.Document.Id, f.Document.Name, FieldNames.Where(p => differs.HasFlag(p.Value)).Select(p => p.Key).ToList()));
            if (request!.Preview) { continue; }
            try { _settings.ApplyDefaults(f.Document.Id, differs); }
            catch (FranchiseException) { failed.Add(f.Document.Id); }
        }

        return new ApplyDefaultsResult(differences, !request!.Preview, failed);
    }

    /// <summary>Changes how long the plugin waits after library changes before syncing collections. Takes effect on the next change.</summary>
    /// <param name="request">Seconds, 1 to 3600.</param>
    /// <returns>The settings.</returns>
    [HttpPut("Sync")]
    public ActionResult<PluginSettings> SetSync([FromBody] SyncSetting request)
    {
        if (request is null || request.ReconcileDelaySeconds is < 1 or > 3600) { return BadRequest("The delay must be between 1 and 3600 seconds."); }
        if (Plugin.Instance is not { } plugin) { throw new FranchiseException(FranchiseError.Unavailable, "The plugin's configuration is not loaded."); }
        plugin.Configuration.ReconcileDelaySeconds = request.ReconcileDelaySeconds;
        plugin.SaveConfiguration();
        return Current();
    }

    private ActionResult<PluginSettings> Current()
    {
        var d = _settings.Defaults();
        var chosen = d.DisplayLibraries ?? [];
        var now = DisplayLibrary.ResolveAll(chosen, _library.AllLibraries(), out var gone);
        var warning = gone == 0 ? null
            : gone == chosen.Count ? "Every library chosen for new franchises no longer exists, so new franchises are shown automatically. Choose libraries again."
            : $"{gone} of the libraries chosen for new franchises no longer exist{(gone == 1 ? "s" : string.Empty)} and {(gone == 1 ? "is" : "are")} ignored.";
        var version = _settings.DefaultsVersion();
        Response.Headers.ETag = version;
        return new PluginSettings(
            new DefaultsSetting(d.ShowInLibrary, d.HideOriginals, now, d.HiddenModes ?? [], d.DefaultMode, d.InlineViewer, d.MatchCollection),
            version,
            _settings.HasCustomDefaults,
            warning,
            Math.Clamp(Plugin.Instance?.Configuration.ReconcileDelaySeconds ?? 30, 1, 3600),
            _settings.Problem,
            _metadata?.TvdbAvailable ?? false);
    }
}
