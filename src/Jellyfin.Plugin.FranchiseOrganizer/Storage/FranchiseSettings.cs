using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>
/// Per-franchise presentation settings, kept apart from the franchise documents (Phase 6): turning a setting on or off
/// never touches a franchise file, its revision or its schema. Unreadable settings count as "all off" (fail open).
/// </summary>
public sealed class FranchiseSettings
{
    private sealed record Content(
        List<Guid>? HideOriginals,
        List<Guid>? NotInLibrary,
        Dictionary<Guid, string>? Descriptions,
        Dictionary<Guid, List<Library.DisplayLibrary>>? DisplayLibraries = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Dictionary<Guid, string>? SortNames = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Dictionary<Guid, FranchiseArtwork>? Artwork = null);

    /// <summary>Longest custom sort name.</summary>
    public const int MaxSortName = 200;

    /// <summary>Longest custom description.</summary>
    public const int MaxDescription = 4000;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private readonly string _path;
    private readonly ILogger<FranchiseSettings> _logger;
    private readonly object _gate = new();
    private HashSet<Guid>? _hide;
    private HashSet<Guid>? _notInLibrary;
    private Dictionary<Guid, string>? _descriptions;
    private Dictionary<Guid, List<Library.DisplayLibrary>>? _display;
    private Dictionary<Guid, string>? _sortNames;
    private Dictionary<Guid, FranchiseArtwork>? _artwork;
    private long _generation;

    /// <summary>Initializes a new instance of the <see cref="FranchiseSettings"/> class.</summary>
    /// <param name="root">Plugin data folder.</param>
    /// <param name="logger">Logger.</param>
    public FranchiseSettings(string root, ILogger<FranchiseSettings> logger)
    {
        _path = Path.Combine(root, "settings.json");
        _logger = logger;
    }

    /// <summary>Gets a counter that changes with every setting change.</summary>
    public long Generation => Interlocked.Read(ref _generation);

    /// <summary>Franchises whose originals are hidden in library listings.</summary>
    /// <returns>Franchise IDs.</returns>
    public IReadOnlySet<Guid> HiddenOriginals()
    {
        lock (_gate)
        {
            return Load().ToHashSet();
        }
    }

    /// <summary>Whether a franchise hides its originals. Off unless set.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>True if on.</returns>
    public bool HidesOriginals(Guid franchiseId)
    {
        lock (_gate)
        {
            return Load().Contains(franchiseId);
        }
    }

    /// <summary>Whether a franchise shows as a card in its libraries. On unless opted out.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>True if shown.</returns>
    public bool ShowsInLibrary(Guid franchiseId)
    {
        lock (_gate)
        {
            Load();
            return !_notInLibrary!.Contains(franchiseId);
        }
    }

    /// <summary>Franchises opted out of library cards.</summary>
    /// <returns>Franchise IDs.</returns>
    public IReadOnlySet<Guid> NotInLibrary()
    {
        lock (_gate)
        {
            Load();
            return _notInLibrary!.ToHashSet();
        }
    }

    /// <summary>Turns hiding on or off for a franchise.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="enabled">New state.</param>
    public void SetHideOriginals(Guid franchiseId, bool enabled)
    {
        lock (_gate)
        {
            var set = Load();
            if (!(enabled ? set.Add(franchiseId) : set.Remove(franchiseId))) { return; }
            Save();
        }
    }

    /// <summary>The administrator's own description of a franchise, or null to use the first series' description.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>Text or null.</returns>
    public string? DescriptionOf(Guid franchiseId)
    {
        lock (_gate)
        {
            Load();
            return _descriptions!.GetValueOrDefault(franchiseId);
        }
    }

    /// <summary>Sets or clears (null or blank) the custom description. Stored here only; no series metadata is touched.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="text">Description.</param>
    public void SetDescription(Guid franchiseId, string? text)
    {
        text = text?.Trim();
        if (text is { Length: > MaxDescription }) { throw new Services.FranchiseException(Services.FranchiseError.Invalid, $"A description is at most {MaxDescription} characters."); }
        lock (_gate)
        {
            Load();
            if (string.IsNullOrEmpty(text) ? !_descriptions!.Remove(franchiseId) : _descriptions!.TryGetValue(franchiseId, out var old) && old == text) { return; }
            if (!string.IsNullOrEmpty(text)) { _descriptions![franchiseId] = text; }
            Save();
        }
    }

    /// <summary>Turns the franchise's library card on or off.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="show">New state.</param>
    public void SetShowInLibrary(Guid franchiseId, bool show)
    {
        lock (_gate)
        {
            Load();
            if (!(show ? _notInLibrary!.Remove(franchiseId) : _notInLibrary!.Add(franchiseId))) { return; }
            Save();
        }
    }

    /// <summary>The libraries an administrator chose to show the franchise card in. Empty means automatic placement: every library holding a member.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The choices as stored (a library may since have been renamed or deleted).</returns>
    public IReadOnlyList<Library.DisplayLibrary> DisplayLibrariesOf(Guid franchiseId)
    {
        lock (_gate)
        {
            Load();
            return _display!.TryGetValue(franchiseId, out var ids) ? ids.ToList() : [];
        }
    }

    /// <summary>Explicit display libraries per franchise (only franchises that have some).</summary>
    /// <returns>Choices by franchise.</returns>
    public IReadOnlyDictionary<Guid, IReadOnlyList<Library.DisplayLibrary>> DisplayLibraries()
    {
        lock (_gate)
        {
            Load();
            return _display!.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<Library.DisplayLibrary>)kv.Value.ToList());
        }
    }

    /// <summary>Sets the display libraries; an empty list returns the franchise to automatic placement. Stored here only: no franchise file changes.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="libraries">Libraries (ID, and name and media paths for following a rename).</param>
    public void SetDisplayLibraries(Guid franchiseId, IEnumerable<Library.DisplayLibrary> libraries)
    {
        var chosen = libraries.Where(l => l.Id != Guid.Empty).DistinctBy(l => l.Id).OrderBy(l => l.Id).ToList();
        lock (_gate)
        {
            Load();
            if (chosen.Count == 0) { if (!_display!.Remove(franchiseId)) { return; } }
            else if (_display!.TryGetValue(franchiseId, out var old) && old.Count == chosen.Count && old.Zip(chosen).All(p => p.First.Id == p.Second.Id && p.First.Name == p.Second.Name && (p.First.Locations ?? []).SequenceEqual(p.Second.Locations ?? []))) { return; }
            else { _display![franchiseId] = chosen; }
            Save();
        }
    }

    /// <summary>Sets the display libraries by ID only (no rename tracking).</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="libraryIds">Library IDs.</param>
    public void SetDisplayLibraries(Guid franchiseId, IEnumerable<Guid> libraryIds) => SetDisplayLibraries(franchiseId, libraryIds.Select(i => new Library.DisplayLibrary(i)));

    /// <summary>The administrator's sort name for a franchise's library card, or null to sort by name.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>Text or null.</returns>
    public string? SortNameOf(Guid franchiseId)
    {
        lock (_gate)
        {
            Load();
            return _sortNames!.GetValueOrDefault(franchiseId);
        }
    }

    /// <summary>Sets or clears (null or blank) the sort name. Stored here only; no series metadata is touched.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="text">Sort name.</param>
    public void SetSortName(Guid franchiseId, string? text)
    {
        text = text?.Trim();
        if (text is { Length: > MaxSortName }) { throw new Services.FranchiseException(Services.FranchiseError.Invalid, $"A sort name is at most {MaxSortName} characters."); }
        lock (_gate)
        {
            Load();
            if (string.IsNullOrEmpty(text) ? !_sortNames!.Remove(franchiseId) : _sortNames!.TryGetValue(franchiseId, out var old) && old == text) { return; }
            if (!string.IsNullOrEmpty(text)) { _sortNames![franchiseId] = text; }
            Save();
        }
    }

    /// <summary>The member artwork an administrator chose for a franchise (poster and backdrop item IDs), or none.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The choice (both null = automatic).</returns>
    public FranchiseArtwork ArtworkOf(Guid franchiseId)
    {
        lock (_gate)
        {
            Load();
            return _artwork!.GetValueOrDefault(franchiseId) ?? new FranchiseArtwork(null, null);
        }
    }

    /// <summary>Sets the artwork choice; both null returns to automatic. The caller validates that the items are members.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="artwork">Choice.</param>
    public void SetArtwork(Guid franchiseId, FranchiseArtwork artwork)
    {
        lock (_gate)
        {
            Load();
            if (artwork.PosterItemId is null && artwork.BackdropItemId is null) { if (!_artwork!.Remove(franchiseId)) { return; } }
            else if (_artwork!.TryGetValue(franchiseId, out var old) && old == artwork) { return; }
            else { _artwork![franchiseId] = artwork; }
            Save();
        }
    }

    // Caller holds the gate and has loaded.
    private void Save()
    {
        FranchiseStore.WriteAtomic(_path, JsonSerializer.SerializeToUtf8Bytes(new Content(_hide!.Order().ToList(), _notInLibrary!.Order().ToList(), _descriptions!.Count == 0 ? null : _descriptions, _display!.Count == 0 ? null : _display, _sortNames!.Count == 0 ? null : _sortNames, _artwork!.Count == 0 ? null : _artwork), Json));
        Interlocked.Increment(ref _generation);
    }

    private HashSet<Guid> Load()
    {
        if (_hide is not null) { return _hide; }
        try
        {
            var content = File.Exists(_path) ? JsonSerializer.Deserialize<Content>(File.ReadAllBytes(_path), Json) : null;
            _hide = (content?.HideOriginals ?? []).ToHashSet();
            _notInLibrary = (content?.NotInLibrary ?? []).ToHashSet();
            _descriptions = content?.Descriptions ?? [];
            _display = content?.DisplayLibraries ?? [];
            _sortNames = content?.SortNames ?? [];
            _artwork = content?.Artwork ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Franchise settings are unreadable; hiding is off and cards are shown for every franchise");
            _hide = [];
            _notInLibrary = [];
            _descriptions = [];
            _display = [];
            _sortNames = [];
            _artwork = [];
        }

        return _hide;
    }
}

/// <summary>An administrator's choice of franchise artwork: member items whose images are used (null = automatic). Nothing is uploaded.</summary>
/// <param name="PosterItemId">Member whose primary image is the poster.</param>
/// <param name="BackdropItemId">Member whose backdrop is the backdrop.</param>
public sealed record FranchiseArtwork(Guid? PosterItemId, Guid? BackdropItemId);
