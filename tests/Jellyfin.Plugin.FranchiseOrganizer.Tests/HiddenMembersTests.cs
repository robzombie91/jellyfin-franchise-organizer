using Jellyfin.Plugin.FranchiseOrganizer.Hiding;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

public sealed class HiddenMembersTests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private HiddenMembers Sut() => new(_w.Store, _w.Settings, _w.Resolver, _w.Users, NullLogger<HiddenMembers>.Instance);

    private async Task<(StoredFranchise F, MediaItem A, MediaItem B)> Franchise(string name = "Saga")
    {
        var a = _w.Series(name + " A", Guid.NewGuid().ToString("N"));
        var b = _w.Series(name + " B", Guid.NewGuid().ToString("N"));
        var f = await _w.Create(name, a, b);
        var box = Guid.NewGuid();
        f = await _w.Store.SetCollectionIdAsync(f.Document.Id, box);
        _w.Users.Visible.UnionWith([a.Id, b.Id, box]);
        return (f, a, b);
    }

    [Fact]
    public async Task DisabledByDefaultThenFollowsTheSetting()
    {
        var (f, a, b) = await Franchise();
        Assert.Empty((await Sut().ForUserAsync(User)).Franchises);
        _w.Settings.SetHideOriginals(f.Document.Id, true);
        var on = (await Sut().ForUserAsync(User)).Franchises.Single();
        Assert.Equal(new[] { a.Id, b.Id }.Order(), on.MemberIds.Order());
        _w.Settings.SetHideOriginals(f.Document.Id, false);
        Assert.Empty((await Sut().ForUserAsync(User)).Franchises);
    }

    [Fact]
    public async Task SettingChangeInvalidatesTheCacheImmediately()
    {
        var (f, _, _) = await Franchise();
        var sut = Sut();
        Assert.Empty((await sut.ForUserAsync(User)).Franchises);
        _w.Settings.SetHideOriginals(f.Document.Id, true);
        Assert.Single((await sut.ForUserAsync(User)).Franchises);
    }

    [Fact]
    public async Task LibraryAndStoreChangesInvalidateTheCache()
    {
        var (f, a, _) = await Franchise();
        _w.Settings.SetHideOriginals(f.Document.Id, true);
        var sut = Sut();
        Assert.Equal(2, (await sut.ForUserAsync(User)).Franchises.Single().MemberIds.Count);
        _w.Users.Visible.Remove(a.Id);
        _w.Users.LibraryChanges++;
        Assert.Single((await sut.ForUserAsync(User)).Franchises.Single().MemberIds);
        await _w.Store.DeleteAsync(f.Document.Id, f.ETag);
        Assert.Empty((await sut.ForUserAsync(User)).Franchises);
    }

    [Fact]
    public async Task OverlappingFranchisesAreBothReportedInNameOrder()
    {
        var shared = _w.Series("Shared", "s1");
        var other = _w.Series("Other", "o1");
        var f1 = await _w.Create("Zeta", shared);
        var f2 = await _w.Create("Alpha", shared, other);
        var box1 = Guid.NewGuid();
        var box2 = Guid.NewGuid();
        await _w.Store.SetCollectionIdAsync(f1.Document.Id, box1);
        await _w.Store.SetCollectionIdAsync(f2.Document.Id, box2);
        _w.Users.Visible.UnionWith([shared.Id, other.Id, box1, box2]);
        _w.Settings.SetHideOriginals(f1.Document.Id, true);
        _w.Settings.SetHideOriginals(f2.Document.Id, true);
        var r = (await Sut().ForUserAsync(User)).Franchises;
        Assert.Equal(["Alpha", "Zeta"], r.Select(x => x.Name));
        Assert.All(r, x => Assert.Contains(shared.Id, x.MemberIds));
    }

    [Fact]
    public async Task PartialAccessHidesOnlyWhatIsVisibleAndNothingWithoutTheCollection()
    {
        var (f, a, b) = await Franchise();
        _w.Settings.SetHideOriginals(f.Document.Id, true);
        _w.Users.Visible.Remove(b.Id);
        Assert.Equal([a.Id], (await Sut().ForUserAsync(User)).Franchises.Single().MemberIds);
        _w.Users.Visible.Remove(f.Document.CollectionId!.Value);
        _w.Users.LibraryChanges++;
        Assert.Empty((await Sut().ForUserAsync(User)).Franchises);
    }

    [Fact]
    public async Task FranchiseWithoutACollectionOrWithANewerSchemaHidesNothing()
    {
        var a = _w.Series("NoBox", "nb");
        var nobox = await _w.Create("NoBox", a);
        _w.Users.Visible.Add(a.Id);
        var (future, _, _) = await Franchise("Future");
        _w.Settings.SetHideOriginals(nobox.Document.Id, true);
        _w.Settings.SetHideOriginals(future.Document.Id, true);
        Assert.Single((await Sut().ForUserAsync(User)).Franchises);
        var path = _w.MainFile(future.Document.Id);
        File.WriteAllText(path, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(path), "\"schemaVersion\"\\s*:\\s*\\d+", "\"schemaVersion\": 99", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        _w.Users.LibraryChanges++;
        var fresh = new FranchiseStoreProbe(_w);
        Assert.Empty((await fresh.Make().ForUserAsync(User)).Franchises);
    }

    [Fact]
    public async Task AFailingLibraryYieldsNothingHidden()
    {
        var (f, _, _) = await Franchise();
        _w.Settings.SetHideOriginals(f.Document.Id, true);
        var sut = new HiddenMembers(_w.Store, _w.Settings, _w.Resolver, new ThrowingLibrary(), NullLogger<HiddenMembers>.Instance);
        Assert.Empty((await sut.ForUserAsync(User)).Franchises);
    }

    [Fact]
    public async Task ComputingNeverWritesAFranchiseOrACollection()
    {
        var (f, _, _) = await Franchise();
        _w.Settings.SetHideOriginals(f.Document.Id, true);
        var before = File.ReadAllText(_w.MainFile(f.Document.Id));
        var writes = _w.Collections.Writes.Count;
        _ = await Sut().ForUserAsync(User);
        Assert.Equal(before, File.ReadAllText(_w.MainFile(f.Document.Id)));
        Assert.Equal(writes, _w.Collections.Writes.Count);
    }

    private sealed class FranchiseStoreProbe(World w)
    {
        public HiddenMembers Make() => new(w.NewStore(), w.Settings, w.Resolver, w.Users, NullLogger<HiddenMembers>.Instance);
    }

    private sealed class ThrowingLibrary : IUserLibrary
    {
        public long ItemsVersion => 0;

        public bool CanSee(Guid userId, Guid itemId) => throw new InvalidOperationException("boom");

        public IReadOnlyList<Guid> LibrariesOf(Guid userId, Guid itemId) => throw new InvalidOperationException();

        public IReadOnlyList<LibraryInfo> AllLibraries() => throw new InvalidOperationException();

        public bool CanAccessLibrary(Guid userId, Guid libraryId) => throw new InvalidOperationException();

        public bool HasPrimaryImage(Guid itemId) => throw new InvalidOperationException();

        public bool HasBackdrop(Guid itemId) => throw new InvalidOperationException();

        public string IndexRevision(Guid userId) => "x";

        public IReadOnlySet<Guid> VisibleIds(Guid userId, IEnumerable<Guid> itemIds) => throw new InvalidOperationException();

        public IReadOnlyList<BaseItemDto> Describe(Guid userId, IReadOnlyList<Guid> itemIds) => throw new InvalidOperationException();
        public IReadOnlyDictionary<Guid, ItemLabel> Labels(Guid userId, IReadOnlyList<Guid> itemIds) => throw new InvalidOperationException();

        public IReadOnlyDictionary<Guid, DateFacts> DateFactsOf(Guid userId, IReadOnlyList<Guid> itemIds) => throw new InvalidOperationException();

        public QueryResult<BaseItemDto>? Seasons(Guid userId, Guid seriesId, int startIndex, int limit) => throw new InvalidOperationException();

        public QueryResult<BaseItemDto>? Episodes(Guid userId, Guid seriesId, Guid seasonId, int startIndex, int limit) => throw new InvalidOperationException();

        public IReadOnlyList<EpisodeKey> EpisodeIndex(Guid userId, Guid seriesId) => throw new InvalidOperationException();
    }
}
