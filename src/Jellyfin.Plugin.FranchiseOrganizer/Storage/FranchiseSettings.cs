using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>
/// Per-franchise presentation settings, kept apart from the franchise documents (Phase 6): turning a setting on or off
/// never touches a franchise file, its revision or its schema. Unreadable settings count as "all off" (fail open).
/// </summary>
public sealed class FranchiseSettings
{
    private sealed record Content(List<Guid>? HideOriginals, List<Guid>? NotInLibrary);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private readonly string _path;
    private readonly ILogger<FranchiseSettings> _logger;
    private readonly object _gate = new();
    private HashSet<Guid>? _hide;
    private HashSet<Guid>? _notInLibrary;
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

    // Caller holds the gate and has loaded.
    private void Save()
    {
        FranchiseStore.WriteAtomic(_path, JsonSerializer.SerializeToUtf8Bytes(new Content(_hide!.Order().ToList(), _notInLibrary!.Order().ToList()), Json));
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
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Franchise settings are unreadable; hiding is off and cards are shown for every franchise");
            _hide = [];
            _notInLibrary = [];
        }

        return _hide;
    }
}
