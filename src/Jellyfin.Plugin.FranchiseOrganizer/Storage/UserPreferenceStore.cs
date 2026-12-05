using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>A user's saved choice for one franchise: the viewing order (by its stable ID) and how it is shown. Either part may be absent.</summary>
/// <param name="ViewId">Viewing order.</param>
/// <param name="Mode">flat, grouped, manual or chronological.</param>
/// <param name="Updated">When the choice was last changed (server time; informational only, never used to decide which write wins).</param>
/// <param name="Rev">Revision of this entry, counted by the server: every accepted change (including a reset) raises it by one. A write names the revision it was based on and is
/// refused when that is no longer the current one, so a delayed or stale request can never replace a newer accepted choice, whatever the clocks of the devices say.
/// A reset keeps the entry as an empty one (ViewId and Mode null) so that the revision survives it. Files from before revisions have none (0): they load unchanged.</param>
public sealed record ViewingPreference(Guid? ViewId, string? Mode, DateTime Updated, long Rev = 0)
{
    /// <summary>Gets a value indicating whether the entry holds a choice (an empty one is what a reset leaves).</summary>
    [JsonIgnore]
    public bool HasChoice => ViewId is not null || Mode is not null;
}

/// <summary>The outcome of a write.</summary>
/// <param name="Applied">False when the write was based on an old revision and was refused; nothing was changed.</param>
/// <param name="Current">The authoritative state after the call (the refused write's caller should adopt it), with its revision; ViewId and Mode are null when nothing is saved.</param>
public sealed record PreferenceWrite(bool Applied, ViewingPreference Current);

/// <summary>
/// Per-user viewing preferences, one small file per user under <c>preferences/</c> in the plugin's data folder (D-040). They are kept apart from
/// franchise documents, so saving a preference never changes a franchise's revision or ETag, and an older plugin version simply ignores the folder.
/// The user is always the authenticated one; nothing here reads or writes another user's file. Writes are atomic, skipped when nothing changed,
/// and an unreadable file is never replaced: it is copied aside and the user's choices read as "none" until it is fixed or removed.
/// </summary>
public sealed class UserPreferenceStore
{
    /// <summary>Current file format.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Most franchises remembered per user; the least recently chosen are dropped beyond it.</summary>
    public const int MaxPerUser = 500;

    /// <summary>The presentation modes a preference may hold.</summary>
    public static readonly IReadOnlyList<string> Modes = ["flat", "grouped", "manual", "chronological"];

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private readonly string _folder;
    private readonly ILogger<UserPreferenceStore> _logger;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, File> _cache = new();

    /// <summary>Initializes a new instance of the <see cref="UserPreferenceStore"/> class.</summary>
    /// <param name="root">Plugin data folder.</param>
    /// <param name="logger">Logger.</param>
    public UserPreferenceStore(string root, ILogger<UserPreferenceStore> logger)
    {
        _folder = Path.Combine(root, "preferences");
        _logger = logger;
    }

    /// <summary>Whether a mode name is one a preference may hold.</summary>
    /// <param name="mode">Mode.</param>
    /// <returns>True if valid.</returns>
    public static bool ValidMode(string? mode) => mode is not null && Modes.Contains(mode);

    /// <summary>The saved choice of a user for a franchise.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchise">Franchise.</param>
    /// <returns>The choice, or null if there is none.</returns>
    public ViewingPreference? Get(Guid user, Guid franchise)
    {
        var state = State(user, franchise);
        return state.HasChoice ? state : null;
    }

    /// <summary>The state with its revision, also when nothing is saved (revision 0, or the revision a reset left).</summary>
    /// <param name="user">User.</param>
    /// <param name="franchise">Franchise.</param>
    /// <returns>The state.</returns>
    public ViewingPreference State(Guid user, Guid franchise)
    {
        lock (_gate)
        {
            return Load(user, out _).Franchises.GetValueOrDefault(franchise.ToString("N")) ?? new ViewingPreference(null, null, default, 0);
        }
    }

    /// <summary>
    /// Saves part or all of a choice, if it is based on the current revision. A field left null keeps its saved value. A write based on any other revision is refused and
    /// the current state is returned instead; it is never retried or merged here. Nothing is written (and the revision stays) when the result equals what is stored.
    /// </summary>
    /// <param name="user">User.</param>
    /// <param name="franchise">Franchise.</param>
    /// <param name="viewId">New viewing order, or null to keep.</param>
    /// <param name="mode">New mode, or null to keep.</param>
    /// <param name="ifRev">The revision the caller last saw.</param>
    /// <param name="now">Current time.</param>
    /// <returns>Whether it was applied, and the authoritative state.</returns>
    public PreferenceWrite Set(Guid user, Guid franchise, Guid? viewId, string? mode, long ifRev, DateTime now)
    {
        if (mode is not null && !ValidMode(mode)) { throw new FranchiseException(FranchiseError.Invalid, "mode must be flat, grouped, manual or chronological."); }
        if (viewId == Guid.Empty) { throw new FranchiseException(FranchiseError.Invalid, "viewId is not valid."); }
        lock (_gate)
        {
            var file = Load(user, out var problem);
            if (problem is not null) { throw new FranchiseException(FranchiseError.Conflict, problem); }
            var key = franchise.ToString("N");
            var old = file.Franchises.GetValueOrDefault(key) ?? new ViewingPreference(null, null, default, 0);
            if (ifRev != old.Rev) { return new PreferenceWrite(false, old); }
            var next = new ViewingPreference(viewId ?? old.ViewId, mode ?? old.Mode, now, old.Rev + 1);
            if (old.ViewId == next.ViewId && old.Mode == next.Mode) { return new PreferenceWrite(true, old); }
            file.Franchises[key] = next;
            Trim(file);
            Save(user, file);
            return new PreferenceWrite(true, next);
        }
    }

    /// <summary>Forgets a user's choice for a franchise ("Reset saved view"), if the caller's revision is the current one. The revision is kept (an empty entry stays) so that a request delayed past the reset cannot bring the choice back.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchise">Franchise.</param>
    /// <param name="ifRev">The revision the caller last saw.</param>
    /// <param name="now">Current time.</param>
    /// <returns>Whether it was applied, and the authoritative state.</returns>
    public PreferenceWrite Clear(Guid user, Guid franchise, long ifRev, DateTime now)
    {
        lock (_gate)
        {
            var file = Load(user, out var problem);
            if (problem is not null) { throw new FranchiseException(FranchiseError.Conflict, problem); }
            var key = franchise.ToString("N");
            var old = file.Franchises.GetValueOrDefault(key) ?? new ViewingPreference(null, null, default, 0);
            if (ifRev != old.Rev) { return new PreferenceWrite(false, old); }
            if (!old.HasChoice) { return new PreferenceWrite(true, old); }
            var next = new ViewingPreference(null, null, now, old.Rev + 1);
            file.Franchises[key] = next;
            Save(user, file);
            return new PreferenceWrite(true, next);
        }
    }

    // Beyond the limit the least valuable entries go first: empty ones (left by resets), then the least recently changed.
    private static void Trim(File file)
    {
        if (file.Franchises.Count <= MaxPerUser) { return; }
        foreach (var drop in file.Franchises.OrderBy(kv => kv.Value.HasChoice).ThenBy(kv => kv.Value.Updated).Take(file.Franchises.Count - MaxPerUser).Select(kv => kv.Key).ToList()) { file.Franchises.Remove(drop); }
    }

    /// <summary>Removes every user's choice for a deleted franchise. Unreadable files are left alone.</summary>
    /// <param name="franchise">Franchise.</param>
    public void ForgetFranchise(Guid franchise)
    {
        lock (_gate)
        {
            if (!Directory.Exists(_folder)) { return; }
            foreach (var path in Directory.EnumerateFiles(_folder, "*.json"))
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var user)) { continue; }
                var file = Load(user, out var problem);
                if (problem is null && file.Franchises.Remove(franchise.ToString("N"))) { Save(user, file); }
            }
        }
    }

    /// <summary>
    /// Sets aside the files of users that are not in the list (to <c>preferences/quarantine/</c>, never deleted; a file moved back restores the choices).
    /// An empty or failed list means the identities could not be resolved, so nothing is touched: a server always has at least one user.
    /// </summary>
    /// <param name="knownUsers">Every user that exists now.</param>
    /// <param name="now">Current time (for the name of the quarantined file).</param>
    /// <returns>How many files were set aside.</returns>
    public int QuarantineUnknownUsers(IReadOnlyCollection<Guid> knownUsers, DateTime now)
    {
        if (knownUsers.Count == 0) { return 0; }
        lock (_gate)
        {
            if (!Directory.Exists(_folder)) { return 0; }
            var moved = 0;
            foreach (var path in Directory.EnumerateFiles(_folder, "*.json").ToList())
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var user) || knownUsers.Contains(user)) { continue; }
                try
                {
                    var quarantine = Path.Combine(_folder, "quarantine");
                    Directory.CreateDirectory(quarantine);
                    System.IO.File.Move(path, Path.Combine(quarantine, $"{user:N}.{now:yyyyMMddHHmmss}.json"));
                    _cache.Remove(user);
                    moved++;
                }
                catch (IOException)
                {
                    // Left where it is; tried again at the next start.
                }
            }

            if (moved > 0) { _logger.LogInformation("{Count} preference file(s) of users that no longer exist were set aside in preferences/quarantine.", moved); }
            return moved;
        }
    }

    private string PathOf(Guid user) => Path.Combine(_folder, user.ToString("N") + ".json");

    private File Load(Guid user, out string? problem)
    {
        problem = null;
        var path = PathOf(user);
        if (!System.IO.File.Exists(path)) { _cache.Remove(user); return new File(); }
        var stamp = System.IO.File.GetLastWriteTimeUtc(path).Ticks ^ new FileInfo(path).Length;
        if (_cache.TryGetValue(user, out var cached) && cached.Stamp == stamp) { return cached; }
        try
        {
            var file = JsonSerializer.Deserialize<File>(System.IO.File.ReadAllBytes(path), Json) ?? throw new JsonException("empty");
            if (file.SchemaVersion > SchemaVersion) { throw new JsonException($"schema {file.SchemaVersion} is newer than this plugin understands"); }
            file.Franchises = file.Franchises?.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value) ?? [];
            file.Stamp = stamp;
            _cache[user] = file;
            return file;
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            problem = "Your saved views could not be read, so they are not being changed. An administrator can repair or remove the preferences file.";
            _logger.LogWarning("A preferences file could not be read ({Reason}); it is left as it is and a copy is kept beside it.", ex.GetType().Name);
            try
            {
                var copy = path + ".unreadable";
                if (!System.IO.File.Exists(copy)) { System.IO.File.Copy(path, copy); }
            }
            catch (IOException)
            {
                // Best effort.
            }

            return new File();
        }
    }

    private void Save(Guid user, File file)
    {
        file.SchemaVersion = SchemaVersion;
        FranchiseStore.WriteAtomic(PathOf(user), JsonSerializer.SerializeToUtf8Bytes(file, Json));
        var path = PathOf(user);
        file.Stamp = System.IO.File.GetLastWriteTimeUtc(path).Ticks ^ new FileInfo(path).Length;
        _cache[user] = file;
    }

    private sealed class File
    {
        public int SchemaVersion { get; set; } = UserPreferenceStore.SchemaVersion;

        public Dictionary<string, ViewingPreference> Franchises { get; set; } = [];

        [JsonIgnore]
        public long Stamp { get; set; }
    }
}
