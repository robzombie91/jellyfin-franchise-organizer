using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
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

    public MediaItem? GetById(Guid id) => Items.FirstOrDefault(i => i.Id == id);

    public IReadOnlyList<MediaItem> FindByProviderIds(MediaKind kind, IReadOnlyDictionary<string, string> providerIds)
        => Items.Where(i => i.Kind == kind && providerIds.Any(p => i.ProviderIds.TryGetValue(p.Key, out var v) && v == p.Value)).ToList();

    public IReadOnlyList<MediaItem> FindByPath(MediaKind kind, string path) => Items.Where(i => i.Kind == kind && i.Path == path).ToList();
}

internal sealed class FakeCollections : ICollectionGateway
{
    public Dictionary<Guid, CollectionState> Sets { get; } = [];

    public List<string> Writes { get; } = [];

    /// <summary>Number of Add calls that silently do nothing (C6).</summary>
    public int IgnoredAdds { get; set; }

    public bool FailCreate { get; set; }

    public CollectionState Put(string name, string? marker, bool managed = true, params Guid[] members)
    {
        var state = new CollectionState(Guid.NewGuid(), name, marker, managed, members);
        Sets[state.Id] = state;
        return state;
    }

    public CollectionState? Get(Guid id) => Sets.GetValueOrDefault(id);

    public IReadOnlyList<CollectionState> FindByMarker(string marker) => Sets.Values.Where(s => s.Marker == marker).ToList();

    public Task<Guid> CreateAsync(string name, string marker)
    {
        if (FailCreate) { throw new IOException("disk full"); }
        Writes.Add("create");
        return Task.FromResult(Put(name, marker).Id);
    }

    public Task AddAsync(Guid id, IReadOnlyList<Guid> itemIds)
    {
        Writes.Add("add");
        if (IgnoredAdds > 0) { IgnoredAdds--; return Task.CompletedTask; }
        Sets[id] = Sets[id] with { MemberIds = [.. Sets[id].MemberIds, .. itemIds] };
        return Task.CompletedTask;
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

    public IReadOnlyList<BaseItemDto> Describe(Guid userId, IReadOnlyList<Guid> itemIds)
        => itemIds.Where(Visible.Contains).Select(i => new BaseItemDto { Id = i }).ToList();

    public QueryResult<BaseItemDto>? Seasons(Guid userId, Guid seriesId, int startIndex, int limit)
    {
        Queried.Add(seriesId);
        return new QueryResult<BaseItemDto>([]);
    }

    public QueryResult<BaseItemDto>? Episodes(Guid userId, Guid seriesId, Guid seasonId, int startIndex, int limit)
        => Seasons(userId, seriesId, startIndex, limit);
}

/// <summary>A store in a temporary directory with the real services around fake Jellyfin gateways.</summary>
internal sealed class World : IDisposable
{
    public World()
    {
        Store = NewStore();
        Resolver = new ReferenceResolver(Library);
        Editor = new FranchiseEditor(Library, Resolver);
        Projector = new CollectionProjector(Store, Resolver, Collections, NullLogger<CollectionProjector>.Instance);
    }

    public string Root { get; } = Directory.CreateTempSubdirectory("fo-test-").FullName;

    public FakeLibrary Library { get; } = new();

    public FakeCollections Collections { get; } = new();

    public FakeUserLibrary Users { get; } = new();

    public FranchiseStore Store { get; }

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
        Projector.Dispose();
        Directory.Delete(Root, true);
    }
}
