using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>A user's saved choice for one franchise: the viewing order (by its stable ID) and how it is shown. Either part may be absent.</summary>
/// <param name="ViewId">Viewing order.</param>
/// <param name="Mode">flat, grouped, manual or chronological.</param>
/// <param name="Updated">When the user last chose.</param>
/// <param name="Seq">The client's sequence number of the choice (milliseconds since 1970 on the choosing device); a write with a lower one is an older choice arriving late and is ignored.</param>
public sealed record ViewingPreference(Guid? ViewId, string? Mode, DateTime Updated, long Seq = 0);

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
    /// <returns>The choice, or null.</returns>
    public ViewingPreference? Get(Guid user, Guid franchise)
    {
        lock (_gate)
        {
            return Load(user, out _).Franchises.GetValueOrDefault(franchise.ToString("N"));
        }
    }

    /// <summary>Saves part or all of a choice. A field left null keeps its saved value; nothing is written when the result equals what is stored.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchise">Franchise.</param>
    /// <param name="viewId">New viewing order, or null to keep.</param>
    /// <param name="mode">New mode, or null to keep.</param>
    /// <param name="now">Current time.</param>
    /// <param name="seq">The client's sequence number; 0 if none.</param>
    /// <returns>The choice after the change (the stored one, unchanged, if this write is older than it).</returns>
    public ViewingPreference Set(Guid user, Guid franchise, Guid? viewId, string? mode, DateTime now, long seq = 0)
    {
        if (mode is not null && !ValidMode(mode)) { throw new FranchiseException(FranchiseError.Invalid, "mode must be flat, grouped, manual or chronological."); }
        if (viewId == Guid.Empty) { throw new FranchiseException(FranchiseError.Invalid, "viewId is not valid."); }
        lock (_gate)
        {
            var file = Load(user, out var problem);
            if (problem is not null) { throw new FranchiseException(FranchiseError.Conflict, problem); }
            var key = franchise.ToString("N");
            var old = file.Franchises.GetValueOrDefault(key);
            if (old is not null && seq > 0 && seq < old.Seq) { return old; }   // an older choice that arrived after a newer one
            var next = new ViewingPreference(viewId ?? old?.ViewId, mode ?? old?.Mode, now, Math.Max(seq, old?.Seq ?? 0));
            if (old is not null && old.ViewId == next.ViewId && old.Mode == next.Mode) { return old; }
            file.Franchises[key] = next;
            if (file.Franchises.Count > MaxPerUser)
            {
                foreach (var drop in file.Franchises.OrderBy(kv => kv.Value.Updated).Take(file.Franchises.Count - MaxPerUser).Select(kv => kv.Key).ToList()) { file.Franchises.Remove(drop); }
            }

            Save(user, file);
            return next;
        }
    }

    /// <summary>Forgets a user's choice for a franchise ("Reset saved view").</summary>
    /// <param name="user">User.</param>
    /// <param name="franchise">Franchise.</param>
    /// <returns>True if something was removed.</returns>
    public bool Clear(Guid user, Guid franchise)
    {
        lock (_gate)
        {
            var file = Load(user, out var problem);
            if (problem is not null) { throw new FranchiseException(FranchiseError.Conflict, problem); }
            if (!file.Franchises.Remove(franchise.ToString("N"))) { return false; }
            Save(user, file);
            return true;
        }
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

    /// <summary>Deletes the files of users that no longer exist.</summary>
    /// <param name="exists">Whether a user ID is still a user.</param>
    /// <returns>How many files were removed.</returns>
    public int PruneUsers(Func<Guid, bool> exists)
    {
        lock (_gate)
        {
            if (!Directory.Exists(_folder)) { return 0; }
            var removed = 0;
            foreach (var path in Directory.EnumerateFiles(_folder, "*.json").ToList())
            {
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var user) && !exists(user))
                {
                    try { System.IO.File.Delete(path); _cache.Remove(user); removed++; }
                    catch (IOException) { /* leave it for next time */ }
                }
            }

            return removed;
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
