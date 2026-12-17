using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

internal sealed class FakeLibrary : ILibraryGateway
{
    public List<MediaItem> Items { get; } = [];

    public MediaItem Add(string name, MediaKind kind = MediaKind.Series, string? path = null, params (string Key, string Value)[] ids)
    {
        var item = new MediaItem(Guid.NewGuid(), kind, name, path ?? "/media/" + name,
            ids.ToDictionary(i => i.Key, i => i.Value, StringComparer.OrdinalIgnoreCase), 2000);
        Items.Add(item);
        return item;
    }

    /// <summary>Provider-ID and path lookups, the queries that must not run for healthy references.</summary>
    public int Searches { get; private set; }

    public LocationState Location { get; set; } = LocationState.Available;

    /// <summary>Locations whose storage check blocks until the event is set, as on a hung mount.</summary>
    public Dictionary<string, ManualResetEventSlim> Hung { get; } = [];

    private int _checks;

    /// <summary>Storage checks started.</summary>
    public int Checks => _checks;

    // The location is the parent directory.
    public string? FindLocation(string path) => Path.GetDirectoryName(path);

    public bool IsLocationReadable(string location)
    {
        Interlocked.Increment(ref _checks);
        if (Hung.TryGetValue(location, out var released))
        {
            released.Wait(TimeSpan.FromSeconds(30));
        }

        return Location == LocationState.Available;
    }

    public MediaItem? GetById(Guid id) => Items.FirstOrDefault(i => i.Id == id);

    public IReadOnlyList<MediaItem> FindByProviderIds(MediaKind kind, IReadOnlyDictionary<string, string> providerIds)
    {
        Searches++;
        return Items.Where(i => i.Kind == kind && providerIds.Any(p => i.ProviderIds.TryGetValue(p.Key, out var v) && v == p.Value)).ToList();
    }

    public IReadOnlyList<MediaItem> FindByPath(MediaKind kind, string path)
    {
        Searches++;
        return Items.Where(i => i.Kind == kind && i.Path == path).ToList();
    }
}

internal sealed class FakeCollections : ICollectionGateway
{
    public Dictionary<Guid, CollectionState> Sets { get; } = [];

    public List<string> Writes { get; } = [];

    /// <summary>Number of Add calls that silently do nothing (C6).</summary>
    public int IgnoredAdds { get; set; }

    public bool FailCreate { get; set; }

    /// <summary>Simulates an interruption right after the collection exists.</summary>
    public bool CrashAfterCreate { get; set; }

    /// <summary>When set, creation yields this ID instead of the planned one.</summary>
    public Guid? ActualId { get; set; }

    /// <summary>When set, CreateAsync returns this existing collection and creates nothing.</summary>
    public Guid? ReturnExisting { get; set; }

    /// <summary>When set, Add waits for it, holding a projection open.</summary>
    public TaskCompletionSource? HoldAdd { get; set; }

    public TaskCompletionSource AddStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int MarkerSearches { get; private set; }

    public CollectionState Put(string name, string? marker, bool managed = true, params Guid[] members)
    {
        var state = new CollectionState(Guid.NewGuid(), name, marker, managed, members, true);
        Sets[state.Id] = state;
        return state;
    }

    /// <summary>Whether the Collections library is unregistered, hiding every collection (N-1).</summary>
    public bool LibraryUnregistered { get; set; }

    public CollectionState? Get(Guid id)
        => Sets.GetValueOrDefault(id) is { } state ? state with { IsInLibrary = !LibraryUnregistered } : null;

    public IReadOnlyList<CollectionState> FindByMarker(string marker)
    {
        MarkerSearches++;
        return Sets.Values.Where(s => s.Marker == marker).ToList();
    }

    public Guid PlannedId(string name, string marker) => new(MD5.HashData(Encoding.UTF8.GetBytes(marker + name)));

    public Task<Guid> CreateAsync(string name, string marker)
    {
        if (FailCreate) { throw new IOException("disk full"); }
        Writes.Add("create");
        if (ReturnExisting is { } existing) { return Task.FromResult(existing); }
        var id = ActualId ?? PlannedId(name, marker);
        Sets[id] = new CollectionState(id, name, marker, true, [], true);
        return CrashAfterCreate ? throw new IOException("interrupted") : Task.FromResult(id);
    }

    public async Task AddAsync(Guid id, IReadOnlyList<Guid> itemIds)
    {
        Writes.Add("add");
        if (HoldAdd is { } hold)
        {
            AddStarted.TrySetResult();
            await hold.Task;
        }

        if (IgnoredAdds > 0) { IgnoredAdds--; return; }
        Sets[id] = Sets[id] with { MemberIds = [.. Sets[id].MemberIds, .. itemIds] };
    }

    public Task RemoveAsync(Guid id, IReadOnlyList<Guid> itemIds)
    {
        Writes.Add("remove");
        Sets[id] = Sets[id] with { MemberIds = Sets[id].MemberIds.Except(itemIds).ToList() };
        return Task.CompletedTask;
    }

    public Task RenameAsync(Guid id, string name)
    {
        Writes.Add("rename");
        Sets[id] = Sets[id] with { Name = name };
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid id)
    {
        Writes.Add("delete");
        Sets.Remove(id);
        return Task.CompletedTask;
    }
}

internal sealed class FakeUserLibrary : IUserLibrary
{
    public HashSet<Guid> Visible { get; } = [];

    public List<Guid> Queried { get; } = [];

    public bool CanSee(Guid userId, Guid itemId) => Visible.Contains(itemId);

    /// <summary>Changes the revision, as an item or account change would.</summary>
    public int LibraryChanges { get; set; }

    // Like the real index revision, it changes whenever what a user can see changes (visibility, episode lists, dates), not only on an explicit counter:
    // cached timelines (Phase 9.4.1B) are keyed on it.
    public string IndexRevision(Guid userId)
    {
        var fingerprint = Visible.Aggregate(0, (h, id) => h ^ id.GetHashCode());
        foreach (var (series, episodes) in Indexes) { fingerprint ^= HashCode.Combine(series, episodes.Count, episodes.Aggregate(0, (h, e) => h ^ e.GetHashCode())); }
        foreach (var (item, date) in Dates) { fingerprint ^= HashCode.Combine(item, date); }
        return $"t{LibraryChanges}.{fingerprint}";
    }

    public long ItemsVersion => LibraryChanges;

    public IReadOnlySet<Guid> VisibleIds(Guid userId, IEnumerable<Guid> itemIds) => itemIds.Where(Visible.Contains).ToHashSet();

    /// <summary>Libraries of items; items not listed are in <see cref="DefaultLibrary"/>.</summary>
    public Dictionary<Guid, Guid[]> Libraries { get; } = [];

    public static Guid DefaultLibrary { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public HashSet<Guid> WithImage { get; } = [];

    public IReadOnlyList<Guid> LibrariesOf(Guid userId, Guid itemId) => Visible.Contains(itemId) ? Libraries.GetValueOrDefault(itemId) ?? [DefaultLibrary] : [];

    /// <summary>Libraries that exist (ids only; named and located by id). Null = every library any item is in.</summary>
    public HashSet<Guid>? ExistingLibraries { get; set; }

    /// <summary>Full library definitions, for rename tests; wins over <see cref="ExistingLibraries"/> when set.</summary>
    public List<LibraryInfo>? LibraryInfos { get; set; }

    /// <summary>Libraries the user cannot open (accessible by default).</summary>
    public HashSet<Guid> BlockedLibraries { get; } = [];

    public IReadOnlyList<LibraryInfo> AllLibraries()
        => LibraryInfos ?? (ExistingLibraries ?? Libraries.Values.SelectMany(v => v).Append(DefaultLibrary).ToHashSet()).Select(i => new LibraryInfo(i, i.ToString("N"), [$"/lib/{i:N}"])).ToList();

    public bool CanAccessLibrary(Guid userId, Guid libraryId) => !BlockedLibraries.Contains(libraryId);

    public bool HasPrimaryImage(Guid itemId) => WithImage.Contains(itemId);

    public HashSet<Guid> WithBackdrop { get; } = [];

    public bool HasBackdrop(Guid itemId) => WithBackdrop.Contains(itemId);

    public Dictionary<Guid, string> Overviews { get; } = [];

    public string? OverviewOf(Guid itemId) => Overviews.GetValueOrDefault(itemId);

    public IReadOnlyList<BaseItemDto> Describe(Guid userId, IReadOnlyList<Guid> itemIds)
        => itemIds.Where(Visible.Contains).Select(i => new BaseItemDto
        {
            Id = i, Name = Names.GetValueOrDefault(i, "item"), PremiereDate = Dates.TryGetValue(i, out var date) ? date : null, UserData = new UserItemDataDto { Key = string.Empty, Played = Played.Contains(i) }
        }).ToList();

    public IReadOnlyDictionary<Guid, ItemLabel> Labels(Guid userId, IReadOnlyList<Guid> itemIds)
        => itemIds.Where(Visible.Contains).Distinct().ToDictionary(i => i, i => new ItemLabel(Names.GetValueOrDefault(i, "item"), null, "Episode"));

    public HashSet<Guid> Played { get; } = [];

    /// <summary>Media file names (bare or with a directory, as Jellyfin stores a path).</summary>
    public Dictionary<Guid, string> Files { get; } = [];

    /// <summary>The series of an episode, and its name.</summary>
    public Dictionary<Guid, (Guid Series, string Name)> SeriesOfEpisode { get; } = [];

    /// <summary>Item kinds (Episode when not listed).</summary>
    public Dictionary<Guid, string> Types { get; } = [];

    public IReadOnlyDictionary<Guid, DateFacts> DateFactsOf(Guid userId, IReadOnlyList<Guid> itemIds)
        => itemIds.Where(Visible.Contains).Distinct().ToDictionary(i => i, i => new DateFacts(Names.GetValueOrDefault(i, "item"), SeriesOfEpisode.TryGetValue(i, out var s) ? s.Name : null,
            SeriesOfEpisode.TryGetValue(i, out var t) ? t.Series : null, Types.GetValueOrDefault(i, SeriesOfEpisode.ContainsKey(i) ? "Episode" : "Movie"), Dates.TryGetValue(i, out var d) ? d : null,
            Files.TryGetValue(i, out var f) ? System.IO.Path.GetFileName(f) : null, null));

    public Dictionary<Guid, DateTime> Dates { get; } = [];

    public Dictionary<Guid, string> Names { get; } = [];

    /// <summary>Seasons Jellyfin would list for a series.</summary>
    public Dictionary<Guid, List<BaseItemDto>> SeasonsOf { get; } = [];

    /// <summary>Episodes Jellyfin would list for a season.</summary>
    public Dictionary<Guid, List<BaseItemDto>> EpisodesOf { get; } = [];

    public QueryResult<BaseItemDto>? Seasons(Guid userId, Guid seriesId, int startIndex, int limit)
    {
        Queried.Add(seriesId);
        return Page(SeasonsOf.GetValueOrDefault(seriesId) ?? [], startIndex, limit);
    }

    public QueryResult<BaseItemDto>? Episodes(Guid userId, Guid seriesId, Guid seasonId, int startIndex, int limit)
        => Page(EpisodesOf.GetValueOrDefault(seasonId) ?? [], startIndex, limit);

    /// <summary>Episode indexes for the timeline, by series.</summary>
    public Dictionary<Guid, List<EpisodeKey>> Indexes { get; } = [];

    public IReadOnlyList<EpisodeKey> EpisodeIndex(Guid userId, Guid seriesId) => Visible.Contains(seriesId) ? Indexes.GetValueOrDefault(seriesId) ?? [] : [];

    /// <summary>Gives a series numbered seasons with a few episodes each.</summary>
    public void AddSeasons(Guid seriesId, params int[] numbers)
    {
        Visible.Add(seriesId);
        SeasonsOf[seriesId] = numbers.Select(n => new BaseItemDto { Id = Guid.NewGuid(), Name = $"Season {n}", IndexNumber = n }).ToList();
        foreach (var season in SeasonsOf[seriesId])
        {
            EpisodesOf[season.Id] = Enumerable.Range(1, 3).Select(e => new BaseItemDto { Id = Guid.NewGuid(), Name = $"S{season.IndexNumber}E{e}", IndexNumber = e }).ToList();
        }
    }

    private static QueryResult<BaseItemDto> Page(List<BaseItemDto> all, int startIndex, int limit)
        => new(startIndex, all.Count, all.Skip(startIndex).Take(limit).ToList());
}

internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Entries.Add((logLevel, formatter(state, exception)));
}

/// <summary>A store in a temporary directory with the real services around fake Jellyfin gateways.</summary>
internal sealed class World : IDisposable
{
    public World()
    {
        Store = NewStore();
        Settings = new FranchiseSettings(Root, NullLogger<FranchiseSettings>.Instance);
        Resolver = new ReferenceResolver(Library);
        Editor = new FranchiseEditor(Library, Resolver);
        Views = new ViewEditor(Library, Resolver);
        Browser = new ViewBrowser(Store, Resolver, Users);
        Switch = new ProjectionSwitch(Root);
        Probe = new LocationProbe(Library, TimeSpan.FromSeconds(5), NullLogger<LocationProbe>.Instance);
        Projector = NewProjector(Probe);
        Reconciler = NewReconciler();
    }

    public ViewEditor Views { get; }

    public ViewBrowser Browser { get; }

    public ProjectionSwitch Switch { get; }

    public Reconciler Reconciler { get; }

    public LocationProbe Probe { get; }

    public RecordingLogger<CollectionProjector> ProjectorLog { get; } = new();

    public CollectionProjector NewProjector(LocationProbe probe)
        => new(Store, Resolver, probe, Collections, Switch, ProjectorLog);

    public Reconciler NewReconciler() => new(Store, Projector, Root, NullLogger<Reconciler>.Instance);

    public string Root { get; } = Directory.CreateTempSubdirectory("fo-test-").FullName;

    public FakeLibrary Library { get; } = new();

    public FakeCollections Collections { get; } = new();

    public FakeUserLibrary Users { get; } = new();

    public FranchiseStore Store { get; }

    public FranchiseSettings Settings { get; }

    public ReferenceResolver Resolver { get; }

    public FranchiseEditor Editor { get; }

    public CollectionProjector Projector { get; }

    public FranchiseStore NewStore() => new(Root, NullLogger<FranchiseStore>.Instance);

    public MediaItem Series(string name, string tvdb) => Library.Add(name, ids: ("Tvdb", tvdb));

    public FranchiseDocument Draft(string name, params MediaItem[] items)
        => Editor.Apply(FranchiseEditor.Empty(), name, items.Select(i => (SourceInput?)new SourceInput(null, i.Id)).ToList(), _ => true);

    public Task<StoredFranchise> Create(string name, params MediaItem[] items) => Store.CreateAsync(Draft(name, items));

    public string MainFile(Guid id) => Path.Combine(Root, "franchises", $"{id:N}.json");

    public void Dispose()
    {
        Reconciler.Dispose();
        Projector.Dispose();
        Directory.Delete(Root, true);
    }
}
