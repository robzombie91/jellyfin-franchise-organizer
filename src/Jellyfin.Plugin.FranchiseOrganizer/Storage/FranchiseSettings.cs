using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>
/// Per-franchise presentation settings, kept apart from the franchise documents (Phase 6): turning a setting on or off
/// never touches a franchise file, its revision or its schema.
/// A missing file means "all off". An UNREADABLE file also reads as "all off" (fail open, so nothing is hidden), but it is never
/// replaced: the original stays on disk, a copy is kept beside it, and every write is refused until an administrator repairs or removes
/// the file and runs "Recheck" (or restarts Jellyfin). Unknown top-level fields written by a later version survive a save.
/// </summary>
public sealed class FranchiseSettings
{
    /// <summary>Longest custom sort name.</summary>
    public const int MaxSortName = 200;

    /// <summary>Longest custom description.</summary>
    public const int MaxDescription = 4000;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private readonly string _path;
    private readonly ILogger<FranchiseSettings> _logger;
    private readonly object _gate = new();
    private State? _state;
    private string? _problem;
    private long _generation;

    /// <summary>Initializes a new instance of the <see cref="FranchiseSettings"/> class.</summary>
    /// <param name="root">Plugin data folder.</param>
    /// <param name="logger">Logger.</param>
    public FranchiseSettings(string root, ILogger<FranchiseSettings> logger)
    {
        _path = Path.Combine(root, "settings.json");
        _logger = logger;
        Images = new CustomArtworkStore(root, logger);
    }

    /// <summary>Gets the storage of uploaded artwork (files only; which image a franchise uses is recorded in this settings file, in <see cref="FranchiseArtwork"/>).</summary>
    public CustomArtworkStore Images { get; }

    /// <summary>Gets a counter that changes with every setting change.</summary>
    public long Generation => Interlocked.Read(ref _generation);

    /// <summary>Gets a description of why the settings file cannot be used (with what to do), or null when it is fine or absent.</summary>
    public string? Problem
    {
        get
        {
            lock (_gate)
            {
                Load();
                return _problem;
            }
        }
    }

    /// <summary>Reads the settings file again, for example after an administrator repaired or removed it. Changes nothing on disk.</summary>
    /// <returns>The problem that remains, or null.</returns>
    public string? Recheck()
    {
        lock (_gate)
        {
            _state = null;
            Load();
            Interlocked.Increment(ref _generation);
            return _problem;
        }
    }

    /// <summary>Franchises whose originals are hidden in library listings.</summary>
    /// <returns>Franchise IDs.</returns>
    public IReadOnlySet<Guid> HiddenOriginals() => Read(s => s.Hide.ToHashSet());

    /// <summary>The viewing modes of the franchise page that are valid names, in display order.</summary>
    public static readonly IReadOnlyList<string> ModeNames = ["flat", "grouped", "manual", "chronological"];

    /// <summary>Gets the modes an administrator hid for a franchise and the default mode they chose (Phase 9.4.1). Nothing hidden and no default unless set.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The hidden modes (in display order) and the chosen default, or null for none.</returns>
    public (IReadOnlyList<string> Hidden, string? Default) ModesOf(Guid franchiseId)
        => Read(s => s.Modes.TryGetValue(franchiseId, out var m) ? (ModeNames.Where(n => m.Hidden.Contains(n)).ToList(), m.Default) : ([], null));

    /// <summary>The valid inline viewer settings: every mode, season groups only, or off.</summary>
    public static readonly IReadOnlyList<string> InlineViewerNames = ["all", "seasons", "disabled"];

    /// <summary>Gets where the inline episode viewer appears on a franchise page. <c>all</c> unless set (franchises made before the setting existed keep the old behaviour).</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>One of <see cref="InlineViewerNames"/>.</returns>
    public string InlineViewerOf(Guid franchiseId)
        => Read(s => s.InlineViewer.TryGetValue(franchiseId, out var v) && InlineViewerNames.Contains(v) ? v : "all");

    /// <summary>Gets the settings a new franchise starts with: the administrator's choice, or the built-in defaults.</summary>
    /// <returns>The defaults.</returns>
    public NewFranchiseDefaults Defaults() => Read(s => s.Defaults ?? NewFranchiseDefaults.BuiltIn);

    /// <summary>Gets whether the administrator has chosen defaults (false means the built-in ones apply).</summary>
    public bool HasCustomDefaults => Read(s => s.Defaults is not null);

    /// <summary>A token for the new-franchise defaults, sent back as If-Match when they are changed.</summary>
    /// <returns>A quoted token.</returns>
    public string DefaultsVersion() => Read(s => DefaultsVersionOf(s.Defaults));

    /// <summary>Stores the settings new franchises start with. Validated as a whole first; nothing changes if anything is invalid.</summary>
    /// <param name="defaults">The defaults (null restores the built-in ones).</param>
    /// <param name="ifMatch">The version last read; null skips the check.</param>
    /// <returns>The version after the change.</returns>
    public string SetDefaults(NewFranchiseDefaults? defaults, string? ifMatch)
    {
        var clean = defaults is null ? null : Normalize(defaults);
        lock (_gate)
        {
            var state = Load();
            RequireWritable();
            if (!string.IsNullOrWhiteSpace(ifMatch) && !string.Equals(ifMatch.Trim(), DefaultsVersionOf(state.Defaults), StringComparison.Ordinal))
            {
                throw new FranchiseException(FranchiseError.PreconditionFailed, "The new franchise defaults changed since they were read. Reload them and apply your changes again.");
            }

            Mutate(s =>
            {
                if (DefaultsVersionOf(s.Defaults) == DefaultsVersionOf(clean)) { return false; }
                s.Defaults = clean;
                return true;
            });
            return DefaultsVersionOf(_state!.Defaults);
        }
    }

    /// <summary>
    /// Gives a newly created (or restored) franchise the new-franchise defaults. Best effort: if the settings file cannot be written, the franchise
    /// is still created and simply uses the plugin's fallbacks (card shown, nothing hidden, every mode, inline viewer everywhere).
    /// </summary>
    /// <param name="franchiseId">The new franchise.</param>
    public void ApplyNewFranchiseDefaults(Guid franchiseId)
    {
        try
        {
            Apply(franchiseId, ChangeFor(Defaults(), DefaultFields.All), null);
        }
        catch (Exception ex) when (ex is FranchiseException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not store the new franchise defaults for franchise {FranchiseId}; it uses the fallbacks", franchiseId);
        }
    }

    /// <summary>Which of the given parts of a franchise's settings differ from the new-franchise defaults.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="fields">The parts to compare.</param>
    /// <returns>The parts that differ.</returns>
    public DefaultFields Differences(Guid franchiseId, DefaultFields fields) => Read(s =>
    {
        var d = s.Defaults ?? NewFranchiseDefaults.BuiltIn;
        var found = DefaultFields.None;
        if (fields.HasFlag(DefaultFields.LibraryCard)
            && (!s.NotInLibrary.Contains(franchiseId) != d.ShowInLibrary || s.Hide.Contains(franchiseId) != (d.HideOriginals && d.ShowInLibrary)))
        {
            found |= DefaultFields.LibraryCard;
        }

        if (fields.HasFlag(DefaultFields.DisplayLibraries)
            && !(s.Display.TryGetValue(franchiseId, out var shown) ? shown.Select(l => l.Id) : []).Order().SequenceEqual((d.DisplayLibraries ?? []).Select(l => l.Id).Order()))
        {
            found |= DefaultFields.DisplayLibraries;
        }

        if (fields.HasFlag(DefaultFields.ViewingModes))
        {
            var m = s.Modes.GetValueOrDefault(franchiseId) ?? new ModeVisibility([], null);
            if (!m.Hidden.SequenceEqual(d.HiddenModes ?? []) || m.Default != d.DefaultMode) { found |= DefaultFields.ViewingModes; }
        }

        if (fields.HasFlag(DefaultFields.InlineViewer) && (s.InlineViewer.GetValueOrDefault(franchiseId) ?? "all") != d.InlineViewer)
        {
            found |= DefaultFields.InlineViewer;
        }

        return found;
    });

    /// <summary>Sets the given parts of a franchise's settings to the new-franchise defaults. Descriptions, sort names and artwork are never touched.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="fields">The parts to set.</param>
    public void ApplyDefaults(Guid franchiseId, DefaultFields fields) => Apply(franchiseId, ChangeFor(Defaults(), fields), null);

    private static PresentationChange ChangeFor(NewFranchiseDefaults d, DefaultFields fields)
    {
        var card = fields.HasFlag(DefaultFields.LibraryCard);
        var modes = fields.HasFlag(DefaultFields.ViewingModes);
        return new PresentationChange(
            ShowInLibrary: card ? d.ShowInLibrary : null,
            HideOriginals: card ? d.HideOriginals && d.ShowInLibrary : null,
            DisplayLibraries: fields.HasFlag(DefaultFields.DisplayLibraries) ? d.DisplayLibraries ?? [] : null,
            HiddenModes: modes ? d.HiddenModes ?? [] : null,
            DefaultMode: modes ? d.DefaultMode ?? string.Empty : null,
            InlineViewer: fields.HasFlag(DefaultFields.InlineViewer) ? d.InlineViewer : null);
    }

    private static NewFranchiseDefaults Normalize(NewFranchiseDefaults d)
    {
        var (hidden, chosen) = NormalizeModes(d.HiddenModes ?? [], d.DefaultMode ?? string.Empty);
        var viewer = string.IsNullOrWhiteSpace(d.InlineViewer) ? NewFranchiseDefaults.BuiltIn.InlineViewer : d.InlineViewer.Trim();
        if (!InlineViewerNames.Contains(viewer)) { throw new FranchiseException(FranchiseError.Invalid, $"\"{viewer}\" is not an inline viewer setting."); }
        return new NewFranchiseDefaults(
            d.ShowInLibrary,
            d.HideOriginals && d.ShowInLibrary,
            NormalizeLibraries(d.DisplayLibraries ?? []),
            ModeNames.Where(hidden!.Contains).ToList(),
            string.IsNullOrEmpty(chosen) ? null : chosen,
            viewer,
            d.MatchCollection);
    }

    private static string DefaultsVersionOf(NewFranchiseDefaults? d)
    {
        var canonical = d is null ? "builtin" : JsonSerializer.Serialize(d, Json);
        return "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)), 0, 8).ToLowerInvariant() + "\"";
    }

    /// <summary>Whether a franchise hides its originals. Off unless set.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>True if on.</returns>
    public bool HidesOriginals(Guid franchiseId) => Read(s => s.Hide.Contains(franchiseId));

    /// <summary>Whether a franchise shows as a card in its libraries. On unless opted out.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>True if shown.</returns>
    public bool ShowsInLibrary(Guid franchiseId) => Read(s => !s.NotInLibrary.Contains(franchiseId));

    /// <summary>Franchises opted out of library cards.</summary>
    /// <returns>Franchise IDs.</returns>
    public IReadOnlySet<Guid> NotInLibrary() => Read(s => s.NotInLibrary.ToHashSet());

    /// <summary>Turns hiding on or off for a franchise.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="enabled">New state.</param>
    public void SetHideOriginals(Guid franchiseId, bool enabled) => Write(s => enabled ? s.Hide.Add(franchiseId) : s.Hide.Remove(franchiseId));

    /// <summary>The administrator's own description of a franchise, or null to use the first series' description.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>Text or null.</returns>
    public string? DescriptionOf(Guid franchiseId) => Read(s => s.Descriptions.GetValueOrDefault(franchiseId));

    /// <summary>Sets or clears (null or blank) the custom description. Stored here only; no series metadata is touched.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="text">Description.</param>
    public void SetDescription(Guid franchiseId, string? text)
    {
        text = NormalizeDescription(text);
        Write(s => SetText(s.Descriptions, franchiseId, text));
    }

    /// <summary>Turns the franchise's library card on or off.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="show">New state.</param>
    public void SetShowInLibrary(Guid franchiseId, bool show) => Write(s => show ? s.NotInLibrary.Remove(franchiseId) : s.NotInLibrary.Add(franchiseId));

    /// <summary>The libraries an administrator chose to show the franchise card in. Empty means automatic placement: every library holding a member.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The choices as stored (a library may since have been renamed or deleted).</returns>
    public IReadOnlyList<Library.DisplayLibrary> DisplayLibrariesOf(Guid franchiseId) => Read(s => s.Display.TryGetValue(franchiseId, out var ids) ? ids.ToList() : []);

    /// <summary>Explicit display libraries per franchise (only franchises that have some).</summary>
    /// <returns>Choices by franchise.</returns>
    public IReadOnlyDictionary<Guid, IReadOnlyList<Library.DisplayLibrary>> DisplayLibraries()
        => Read(s => s.Display.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<Library.DisplayLibrary>)kv.Value.ToList()));

    /// <summary>Sets the display libraries; an empty list returns the franchise to automatic placement. Stored here only: no franchise file changes.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="libraries">Libraries (ID, and name and media paths for following a rename).</param>
    public void SetDisplayLibraries(Guid franchiseId, IEnumerable<Library.DisplayLibrary> libraries)
    {
        var chosen = NormalizeLibraries(libraries);
        Write(s => SetLibraries(s, franchiseId, chosen));
    }

    /// <summary>Sets the display libraries by ID only (no rename tracking).</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="libraryIds">Library IDs.</param>
    public void SetDisplayLibraries(Guid franchiseId, IEnumerable<Guid> libraryIds) => SetDisplayLibraries(franchiseId, libraryIds.Select(i => new Library.DisplayLibrary(i)));

    /// <summary>The administrator's sort name for a franchise's library card, or null to sort by name.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>Text or null.</returns>
    public string? SortNameOf(Guid franchiseId) => Read(s => s.SortNames.GetValueOrDefault(franchiseId));

    /// <summary>Sets or clears (null or blank) the sort name. Stored here only; no series metadata is touched.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="text">Sort name (at most 200 characters, no control characters).</param>
    public void SetSortName(Guid franchiseId, string? text)
    {
        text = NormalizeSortName(text);
        Write(s => SetText(s.SortNames, franchiseId, text));
    }

    /// <summary>The member artwork an administrator chose for a franchise (stable source references), or none.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The choice (both null = automatic).</returns>
    public FranchiseArtwork ArtworkOf(Guid franchiseId) => Read(s => s.Artwork.GetValueOrDefault(franchiseId) ?? new FranchiseArtwork(null, null));

    /// <summary>Sets the artwork choice; both null returns to automatic. The caller validates that the sources belong to the franchise.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="artwork">Choice.</param>
    public void SetArtwork(Guid franchiseId, FranchiseArtwork artwork) => Write(s => SetArt(s, franchiseId, artwork));

    /// <summary>The files of uploaded artwork a franchise's settings refer to (everything else in its artwork folder is garbage).</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>File names.</returns>
    public IReadOnlyList<string> ReferencedArtworkFiles(Guid franchiseId)
        => Read(s => s.Artwork.GetValueOrDefault(franchiseId) is { } a ? new[] { a.PosterCustom?.File, a.BackdropCustom?.File }.OfType<string>().ToList() : []);

    /// <summary>Removes every setting of a franchise (used when the franchise is deleted).</summary>
    /// <param name="franchiseId">Franchise.</param>
    public void Forget(Guid franchiseId) => Write(s =>
    {
        var changed = s.Hide.Remove(franchiseId);
        changed |= s.NotInLibrary.Remove(franchiseId);
        changed |= s.Descriptions.Remove(franchiseId);
        changed |= s.Display.Remove(franchiseId);
        changed |= s.SortNames.Remove(franchiseId);
        changed |= s.Artwork.Remove(franchiseId);
        changed |= s.Modes.Remove(franchiseId);
        changed |= s.InlineViewer.Remove(franchiseId);
        return changed;
    });

    /// <summary>
    /// A token for one franchise's presentation settings. It changes whenever any of them changes, and is the value administrators send
    /// back as If-Match, so two sessions cannot silently overwrite each other.
    /// </summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>A quoted token.</returns>
    public string VersionOf(Guid franchiseId) => Read(s => VersionOf(s, franchiseId));

    /// <summary>
    /// Applies a whole presentation change as one unit: the version is checked, every field is validated, and only then is anything
    /// written, with one atomic file replacement. A rejected request changes nothing, in memory or on disk.
    /// </summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="change">Fields to change (null leaves a field as it is).</param>
    /// <param name="ifMatch">The version the administrator last read; null skips the check (older clients).</param>
    /// <returns>The version after the change.</returns>
    public string Apply(Guid franchiseId, PresentationChange change, string? ifMatch)
    {
        var description = change.Description is null ? null : NormalizeDescription(change.Description);
        var sortName = change.SortName is null ? null : NormalizeSortName(change.SortName);
        var libraries = change.DisplayLibraries is null ? null : NormalizeLibraries(change.DisplayLibraries);
        var modes = NormalizeModes(change.HiddenModes, change.DefaultMode);
        var inlineViewer = change.InlineViewer?.Trim();
        if (inlineViewer is not null && !InlineViewerNames.Contains(inlineViewer))
        {
            throw new FranchiseException(FranchiseError.Invalid, $"\"{inlineViewer}\" is not an inline viewer setting.");
        }

        lock (_gate)
        {
            var state = Load();
            RequireWritable();
            if (!string.IsNullOrWhiteSpace(ifMatch) && !string.Equals(ifMatch.Trim(), VersionOf(state, franchiseId), StringComparison.Ordinal))
            {
                throw new FranchiseException(FranchiseError.PreconditionFailed, "The presentation settings changed since they were read. Reload them and apply your changes again.");
            }

            Mutate(s =>
            {
                var changed = false;
                if (change.ShowInLibrary is { } show) { changed |= show ? s.NotInLibrary.Remove(franchiseId) : s.NotInLibrary.Add(franchiseId); }
                if (change.HideOriginals is { } hide) { changed |= hide ? s.Hide.Add(franchiseId) : s.Hide.Remove(franchiseId); }
                if (description is not null) { changed |= SetText(s.Descriptions, franchiseId, description); }
                if (sortName is not null) { changed |= SetText(s.SortNames, franchiseId, sortName); }
                if (libraries is not null) { changed |= SetLibraries(s, franchiseId, libraries); }
                if (change.Artwork is { } art) { changed |= SetArt(s, franchiseId, art); }
                if (change.HiddenModes is not null || change.DefaultMode is not null) { changed |= SetModes(s, franchiseId, modes, change.HiddenModes is not null, change.DefaultMode is not null); }
                if (inlineViewer is not null) { changed |= SetInlineViewer(s, franchiseId, inlineViewer); }
                return changed;
            });
            return VersionOf(_state!, franchiseId);
        }
    }

    private static string NormalizeDescription(string? text)
    {
        text = text?.Trim() ?? string.Empty;
        return text.Length > MaxDescription ? throw new FranchiseException(FranchiseError.Invalid, $"A description is at most {MaxDescription} characters.") : text;
    }

    private static string NormalizeSortName(string? text)
    {
        text = text?.Trim() ?? string.Empty;
        if (text.Length > MaxSortName) { throw new FranchiseException(FranchiseError.Invalid, $"A sort name is at most {MaxSortName} characters."); }
        return text.Any(char.IsControl) ? throw new FranchiseException(FranchiseError.Invalid, "A sort name cannot contain control characters (line breaks, tabs and the like).") : text;
    }

    // Hidden modes are a set of valid names; the default (empty = no choice) must be a valid, enabled mode, and at least one mode must stay enabled. Null parts are "leave as it is" and are checked by SetModes against what is stored.
    private static (List<string>? Hidden, string? Default) NormalizeModes(IReadOnlyList<string>? hidden, string? defaultMode)
    {
        var names = hidden?.Select(x => x?.Trim() ?? string.Empty).Distinct().ToList();
        if (names?.FirstOrDefault(x => !ModeNames.Contains(x)) is { } bad) { throw new FranchiseException(FranchiseError.Invalid, $"\"{bad}\" is not a viewing mode."); }
        if (names is not null && ModeNames.All(names.Contains)) { throw new FranchiseException(FranchiseError.Invalid, "At least one viewing mode must stay enabled."); }
        var chosen = defaultMode?.Trim();
        if (!string.IsNullOrEmpty(chosen) && !ModeNames.Contains(chosen)) { throw new FranchiseException(FranchiseError.Invalid, $"\"{chosen}\" is not a viewing mode."); }
        if (!string.IsNullOrEmpty(chosen) && names is not null && names.Contains(chosen)) { throw new FranchiseException(FranchiseError.Invalid, "The default viewing mode cannot be a hidden mode."); }
        return (names, chosen);
    }

    private static bool SetModes(State s, Guid id, (List<string>? Hidden, string? Default) change, bool hiddenGiven, bool defaultGiven)
    {
        var old = s.Modes.GetValueOrDefault(id) ?? new ModeVisibility([], null);
        var hidden = hiddenGiven ? change.Hidden! : old.Hidden;
        var chosen = defaultGiven ? (string.IsNullOrEmpty(change.Default) ? null : change.Default) : old.Default;
        if (chosen is not null && hidden.Contains(chosen)) { throw new FranchiseException(FranchiseError.Invalid, "The default viewing mode cannot be a hidden mode."); }
        var next = new ModeVisibility(ModeNames.Where(hidden.Contains).ToList(), chosen);
        if (next.Hidden.SequenceEqual(old.Hidden) && next.Default == old.Default) { return false; }
        if (next.Hidden.Count == 0 && next.Default is null) { return s.Modes.Remove(id); }
        s.Modes[id] = next;
        return true;
    }

    // "all" is the default, so it is stored as no entry.
    private static bool SetInlineViewer(State s, Guid id, string value)
    {
        if (value == "all") { return s.InlineViewer.Remove(id); }
        if (s.InlineViewer.TryGetValue(id, out var old) && old == value) { return false; }
        s.InlineViewer[id] = value;
        return true;
    }

    private static List<Library.DisplayLibrary> NormalizeLibraries(IEnumerable<Library.DisplayLibrary> libraries)
        => libraries.Where(l => l.Id != Guid.Empty).DistinctBy(l => l.Id).OrderBy(l => l.Id).ToList();

    private static bool SetText(Dictionary<Guid, string> map, Guid id, string text)
    {
        if (text.Length == 0) { return map.Remove(id); }
        if (map.TryGetValue(id, out var old) && old == text) { return false; }
        map[id] = text;
        return true;
    }

    private static bool SetLibraries(State s, Guid id, List<Library.DisplayLibrary> chosen)
    {
        if (chosen.Count == 0) { return s.Display.Remove(id); }
        if (s.Display.TryGetValue(id, out var old) && old.Count == chosen.Count && old.Zip(chosen).All(p => p.First.Id == p.Second.Id && p.First.Name == p.Second.Name && (p.First.Locations ?? []).SequenceEqual(p.Second.Locations ?? []))) { return false; }
        s.Display[id] = chosen;
        return true;
    }

    private static bool SetArt(State s, Guid id, FranchiseArtwork art)
    {
        if (art.PosterSourceId is null && art.BackdropSourceId is null && art.PosterCustom is null && art.BackdropCustom is null) { return s.Artwork.Remove(id); }
        if (s.Artwork.TryGetValue(id, out var old) && old == art) { return false; }
        s.Artwork[id] = art;
        return true;
    }

    private static string VersionOf(State s, Guid id)
    {
        var art = s.Artwork.GetValueOrDefault(id);
        var libraries = s.Display.TryGetValue(id, out var l) ? string.Join(",", l.Select(x => $"{x.Id:N}|{x.Name}|{string.Join("/", x.Locations ?? [])}")) : string.Empty;
        var modes = s.Modes.GetValueOrDefault(id);
        var canonical = (s.InlineViewer.TryGetValue(id, out var inline) ? $"i={inline};" : string.Empty) + (modes is null ? string.Empty : $"m={string.Join("|", modes.Hidden)}/{modes.Default};") + $"h={s.Hide.Contains(id)};n={s.NotInLibrary.Contains(id)};d={s.Descriptions.GetValueOrDefault(id)};s={s.SortNames.GetValueOrDefault(id)};l={libraries};p={art?.PosterSourceId:N};b={art?.BackdropSourceId:N}" + (art?.PosterCustom is null && art?.BackdropCustom is null ? string.Empty : $";pc={art?.PosterCustom?.Sha256};bc={art?.BackdropCustom?.Sha256}");
        return "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)), 0, 8).ToLowerInvariant() + "\"";
    }

    private T Read<T>(Func<State, T> read)
    {
        lock (_gate)
        {
            return read(Load());
        }
    }

    private void Write(Func<State, bool> change)
    {
        lock (_gate)
        {
            Load();
            RequireWritable();
            Mutate(change);
        }
    }

    // Caller holds the gate. The change is made to a copy; the file is replaced atomically; only then does the copy become the state. If the write
    // fails, memory and disk still agree (both unchanged).
    private void Mutate(Func<State, bool> change)
    {
        var next = _state!.Clone();
        if (!change(next)) { return; }
        FranchiseStore.WriteAtomic(_path, JsonSerializer.SerializeToUtf8Bytes(next.ToContent(), Json));
        _state = next;
        Interlocked.Increment(ref _generation);
    }

    private void RequireWritable()
    {
        if (_problem is not null) { throw new FranchiseException(FranchiseError.Conflict, _problem); }
    }

    // Caller holds the gate.
    private State Load()
    {
        if (_state is not null) { return _state; }
        _problem = null;
        if (!File.Exists(_path)) { return _state = new State(); } // missing is normal: everything off

        byte[]? bytes = null;
        try
        {
            bytes = File.ReadAllBytes(_path);
            var content = JsonSerializer.Deserialize<Content>(bytes, Json) ?? throw new JsonException("the file holds no settings object");
            return _state = State.From(content);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            var copy = bytes is null ? null : KeepCopy(bytes);
            _problem = $"The franchise settings file ({_path}) cannot be read: {ex.Message} Franchise cards and hiding fall back to the defaults (nothing is hidden), and changes to presentation settings are refused so the file is not overwritten. "
                + (copy is null ? string.Empty : $"A copy was kept at {copy}. ")
                + "To recover: fix the JSON, or move the file away to start with defaults, then choose Recheck in the administration page (or restart Jellyfin). The plugin never repairs or deletes the file itself.";
            _logger.LogWarning(ex, "Franchise settings are unreadable; the file is left untouched, hiding is off and presentation writes are refused");
            return _state = new State();
        }
    }

    private string? KeepCopy(byte[] bytes)
    {
        try
        {
            var copy = _path + ".unreadable-" + Convert.ToHexString(SHA256.HashData(bytes), 0, 4).ToLowerInvariant();
            if (!File.Exists(copy)) { File.WriteAllBytes(copy, bytes); }
            return copy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The shape of settings.json. Fields added by this version are left out while empty, so an older file round-trips byte for byte; unknown fields survive.
    private sealed class Content
    {
        public List<Guid>? HideOriginals { get; set; }

        public List<Guid>? NotInLibrary { get; set; }

        public Dictionary<Guid, string>? Descriptions { get; set; }

        public Dictionary<Guid, List<Library.DisplayLibrary>>? DisplayLibraries { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<Guid, string>? SortNames { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<Guid, FranchiseArtwork>? Artwork { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<Guid, ModeVisibility>? Modes { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<Guid, string>? InlineViewer { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public NewFranchiseDefaults? NewFranchiseDefaults { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra { get; set; }
    }

    private sealed class State
    {
        public HashSet<Guid> Hide { get; init; } = [];

        public HashSet<Guid> NotInLibrary { get; init; } = [];

        public Dictionary<Guid, string> Descriptions { get; init; } = [];

        public Dictionary<Guid, List<Library.DisplayLibrary>> Display { get; init; } = [];

        public Dictionary<Guid, string> SortNames { get; init; } = [];

        public Dictionary<Guid, FranchiseArtwork> Artwork { get; init; } = [];

        public Dictionary<Guid, ModeVisibility> Modes { get; init; } = [];

        public Dictionary<Guid, string> InlineViewer { get; init; } = [];

        public NewFranchiseDefaults? Defaults { get; set; }

        public Dictionary<string, JsonElement>? Extra { get; init; }

        public static State From(Content c) => new()
        {
            Hide = (c.HideOriginals ?? []).ToHashSet(),
            NotInLibrary = (c.NotInLibrary ?? []).ToHashSet(),
            Descriptions = c.Descriptions ?? [],
            Display = c.DisplayLibraries ?? [],
            SortNames = c.SortNames ?? [],
            Artwork = c.Artwork ?? [],
            Modes = c.Modes ?? [],
            InlineViewer = c.InlineViewer ?? [],
            Defaults = c.NewFranchiseDefaults,
            Extra = c.Extra,
        };

        public State Clone() => new()
        {
            Hide = Hide.ToHashSet(),
            NotInLibrary = NotInLibrary.ToHashSet(),
            Descriptions = new Dictionary<Guid, string>(Descriptions),
            Display = Display.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()),
            SortNames = new Dictionary<Guid, string>(SortNames),
            Artwork = new Dictionary<Guid, FranchiseArtwork>(Artwork),
            Modes = new Dictionary<Guid, ModeVisibility>(Modes),
            InlineViewer = new Dictionary<Guid, string>(InlineViewer),
            Defaults = Defaults,
            Extra = Extra is null ? null : new Dictionary<string, JsonElement>(Extra),
        };

        public Content ToContent() => new()
        {
            HideOriginals = Hide.Order().ToList(),
            NotInLibrary = NotInLibrary.Order().ToList(),
            Descriptions = Descriptions.Count == 0 ? null : Descriptions,
            DisplayLibraries = Display.Count == 0 ? null : Display,
            SortNames = SortNames.Count == 0 ? null : SortNames,
            Artwork = Artwork.Count == 0 ? null : Artwork,
            Modes = Modes.Count == 0 ? null : Modes,
            InlineViewer = InlineViewer.Count == 0 ? null : InlineViewer,
            NewFranchiseDefaults = Defaults,
            Extra = Extra is { Count: > 0 } ? Extra : null,
        };
    }
}

/// <summary>
/// An administrator's choice of franchise artwork: the franchise's own sources (series or movies, never uploads) whose images are used; null = automatic.
/// A source is the plugin's stable key for a member, so the choice follows the member when its file is renamed or moved. The poster is the source item's
/// primary image and the backdrop its first backdrop; a series source stands for the series item (its seasons' images are not selectable).
/// </summary>
/// <param name="PosterSourceId">Source whose primary image is the poster.</param>
/// <param name="BackdropSourceId">Source whose backdrop is the backdrop.</param>
/// <param name="PosterCustom">An uploaded poster (plugin-managed file); takes the place of <paramref name="PosterSourceId"/> (a slot is automatic, a member or custom, never two).</param>
/// <param name="BackdropCustom">An uploaded backdrop (same rules).</param>
public sealed record FranchiseArtwork(Guid? PosterSourceId, Guid? BackdropSourceId, CustomImage? PosterCustom = null, CustomImage? BackdropCustom = null);

/// <summary>An administrator's choice of which viewing modes users see (Phase 9.4.1).</summary>
/// <param name="Hidden">Modes hidden from the franchise page (flat, grouped, manual, chronological).</param>
/// <param name="Default">The mode shown when a user has no valid remembered one, or null for the automatic choice.</param>
public sealed record ModeVisibility(IReadOnlyList<string> Hidden, string? Default);

/// <summary>A presentation change; every field is optional (null leaves it as it is).</summary>
/// <param name="ShowInLibrary">Card on or off.</param>
/// <param name="HideOriginals">Hiding on or off.</param>
/// <param name="Description">Description (empty clears).</param>
/// <param name="SortName">Sort name (empty clears).</param>
/// <param name="DisplayLibraries">Display libraries (empty = automatic).</param>
/// <param name="Artwork">Artwork choice (both null = automatic).</param>
/// <param name="HiddenModes">Viewing modes hidden from users (empty shows all; null leaves it as it is).</param>
/// <param name="DefaultMode">Default viewing mode (empty clears it; null leaves it as it is).</param>
/// <param name="InlineViewer">Where the inline episode viewer appears: all, seasons or disabled (null leaves it as it is).</param>
public sealed record PresentationChange(bool? ShowInLibrary = null, bool? HideOriginals = null, string? Description = null, string? SortName = null, IReadOnlyList<Library.DisplayLibrary>? DisplayLibraries = null, FranchiseArtwork? Artwork = null, IReadOnlyList<string>? HiddenModes = null, string? DefaultMode = null, string? InlineViewer = null);

/// <summary>The settings a new franchise starts with (Plugin settings → New franchise defaults). Stored in settings.json; an older version keeps them untouched.</summary>
/// <param name="ShowInLibrary">Show the franchise card in library listings.</param>
/// <param name="HideOriginals">Hide the franchise's original entries in listings (only with the card shown).</param>
/// <param name="DisplayLibraries">Libraries to show the card in; empty = automatic (every library holding a member).</param>
/// <param name="HiddenModes">Viewing modes hidden on the franchise page.</param>
/// <param name="DefaultMode">The viewing mode users start in, or null for automatic.</param>
/// <param name="InlineViewer">Where the inline episode viewer appears: all, seasons or disabled.</param>
/// <param name="MatchCollection">Match the collection on TMDB automatically when most of the franchise's movies belong to one TMDB collection.</param>
public sealed record NewFranchiseDefaults(bool ShowInLibrary = true, bool HideOriginals = false, IReadOnlyList<Library.DisplayLibrary>? DisplayLibraries = null, IReadOnlyList<string>? HiddenModes = null, string? DefaultMode = null, string InlineViewer = "seasons", bool MatchCollection = false)
{
    /// <summary>Gets the defaults used until an administrator chooses others (those of 1.0.0.4: card shown, nothing hidden, inline viewer for Seasons and Shows).</summary>
    public static NewFranchiseDefaults BuiltIn { get; } = new();
}

/// <summary>The parts of a franchise's settings the new-franchise defaults cover, for applying them to existing franchises.</summary>
[Flags]
public enum DefaultFields
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Whether the card is shown and the originals hidden.</summary>
    LibraryCard = 1,

    /// <summary>Which libraries show the card.</summary>
    DisplayLibraries = 2,

    /// <summary>Hidden viewing modes and the default mode.</summary>
    ViewingModes = 4,

    /// <summary>Where the inline episode viewer appears.</summary>
    InlineViewer = 8,

    /// <summary>Everything.</summary>
    All = LibraryCard | DisplayLibraries | ViewingModes | InlineViewer,
}
