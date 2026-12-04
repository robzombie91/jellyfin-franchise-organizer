using System.Text.Json.Nodes;
using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>
/// Regression tests for the Phase 4-5 targeted review (CODE_REVIEW.md, findings P5-*, decision D-034). Each one failed
/// on commit 8745489 or is the first test of a behaviour the review required.
/// </summary>
public sealed class RemediationEngineTests
{
    private static readonly TimelineEngine Engine = new();
    private static DateTime D(int year, int month = 1, int day = 1) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static FranchiseView View(params ViewNode[] nodes) => new()
    {
        Id = Guid.NewGuid(), Name = "v", Presentation = Presentation.Flat, Nodes = nodes, SectionOverrides = []
    };

    private static SeriesNode Node(Guid source) => new() { Id = Guid.NewGuid(), SourceId = source };

    private static ItemNode Single(Guid source, EpisodeAnchor? anchor = null) => new() { Id = Guid.NewGuid(), SourceId = source, Anchor = anchor };

    private static Guid[] Ids(IEnumerable<TimelineEntry> e) => e.Select(x => x.ItemId).ToArray();

    private static (int? Number, int Count)[] Seasons(params (int? Number, int Count)[] s) => s;

    private static DateTime? None(int? season, int episode) => null;

    [Theory]
    [InlineData(TimelineOrder.Manual)]
    [InlineData(TimelineOrder.Chronological)]
    public void SeasonsNumberedByYearOrderAmongTheirOwnNodeAndAnchorsAcceptThem(TimelineOrder order)
    {
        // P5-H-1: season 2019 used to get an offset of 2.019 and sorted after the whole next node.
        var lib = new Lib();
        var a = lib.Series(Seasons((2019, 2), (2020, 2)), None);
        var b = lib.Series(Seasons((1, 1)), None);
        var movie = lib.Item(null);
        var view = View(Node(a.Source), Node(b.Source), Single(lib.Source(movie), new EpisodeAnchor(a.Source, 2020, 1, AnchorPlacement.Before)));

        var entries = Engine.Build(view, order, lib);

        Assert.Equal([a.Ids[(2019, 1)], a.Ids[(2019, 2)], movie, a.Ids[(2020, 1)], a.Ids[(2020, 2)], b.Ids[(1, 1)]], Ids(entries));
    }

    [Fact]
    public void SeasonOrderIsStructuredNotFractional()
    {
        Assert.True(TimelineEngine.SeasonOrder(0) < TimelineEngine.SeasonOrder(1));
        Assert.True(TimelineEngine.SeasonOrder(2020) < TimelineEngine.SeasonOrder(9999));
        Assert.True(TimelineEngine.SeasonOrder(9999) < TimelineEngine.SeasonOrder(-1));
        Assert.True(TimelineEngine.SeasonOrder(-1) < TimelineEngine.SeasonOrder(-2));
    }

    [Fact]
    public void AnchorsAroundAMultiEpisodeFileLandBesideTheWholeFile()
    {
        // P5-M-1: a file covering E5-E6. "Before E6" used to land after it; E6 could not be addressed at all.
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 6)), None);
        lib.Widen(a.Item, a.Ids[(1, 5)], 6);
        lib.Remove(a.Item, a.Ids[(1, 6)]);
        var file = a.Ids[(1, 5)];
        var (m1, m2, m3, m4) = (lib.Item(null), lib.Item(null), lib.Item(null), lib.Item(null));
        var series = Node(a.Source);
        var view = View(series,
            Single(lib.Source(m1), new EpisodeAnchor(a.Source, 1, 6, AnchorPlacement.Before)),
            Single(lib.Source(m2), new EpisodeAnchor(a.Source, 1, 6, AnchorPlacement.After)),
            Single(lib.Source(m3), new EpisodeAnchor(a.Source, 1, 5, AnchorPlacement.After)),
            Single(lib.Source(m4), new EpisodeAnchor(a.Source, 1, 5, AnchorPlacement.Before)));

        var ids = Ids(Engine.Build(view, TimelineOrder.Manual, lib));

        // Both "before" anchors sit before the file, both "after" anchors after it; ties keep the order of the view.
        Assert.Equal([a.Ids[(1, 1)], a.Ids[(1, 2)], a.Ids[(1, 3)], a.Ids[(1, 4)], m1, m4, file, m2, m3], ids);
    }

    [Fact]
    public void AnOverrideOnAnyNumberOfAMultiEpisodeFileAppliesAndTheFirstNumberWins()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 3)), None);
        lib.Widen(a.Item, a.Ids[(1, 2)], 3);
        lib.Remove(a.Item, a.Ids[(1, 3)]);
        var series = Node(a.Source);
        FranchiseView With(params EntryOverride[] o) => View(series) with { EntryOverrides = o };

        // Hidden by its second number.
        var hidden = Engine.Build(With(new EntryOverride { Key = new EntryKey(series.Id, 1, 3), Hidden = true }), TimelineOrder.Manual, lib);
        Assert.Equal([a.Ids[(1, 1)]], Ids(hidden));

        // Overrides on both numbers: the first number's override applies whole (here: a date, not hidden).
        var both = Engine.Build(With(
            new EntryOverride { Key = new EntryKey(series.Id, 1, 3), Hidden = true },
            new EntryOverride { Key = new EntryKey(series.Id, 1, 2), Date = D(2005) }), TimelineOrder.Chronological, lib);
        Assert.Equal(DateSource.Override, both.Single(e => e.ItemId == a.Ids[(1, 2)]).Source);
    }

    [Fact]
    public void EqualEpisodeNumbersKeepJellyfinsOrderNotTheIdOrder()
    {
        // P5-L-3: ties used to fall through to the item ID, an MD5 of the path.
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 1)), None);
        // Fixed identities in descending order: index order never equals ID order, so the precondition below always holds.
        var first = lib.Append(a.Item, 1, 1, new Guid("ffffffff-0000-0000-0000-000000000003"));
        var second = lib.Append(a.Item, 1, 1, new Guid("ffffffff-0000-0000-0000-000000000002"));
        var third = lib.Append(a.Item, 1, 1, new Guid("ffffffff-0000-0000-0000-000000000001"));
        var expected = new[] { a.Ids[(1, 1)], first, second, third };
        Assert.NotEqual(expected.Order().ToArray(), expected); // The test only means something if ID order differs from index order.

        Assert.Equal(expected, Ids(Engine.Build(View(Node(a.Source)), TimelineOrder.Manual, lib)));
        Assert.Equal(expected, Ids(Engine.Build(View(Node(a.Source)), TimelineOrder.Chronological, lib)));
    }

    [Fact]
    public void MissingDatesAreInheritedAcrossNodesOfOneSeries()
    {
        // P5-L-6: a series split into season nodes inherited within each node only.
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 2), (2, 2)), (s, e) => s == 1 ? D(2001, 1, e) : null);
        var other = lib.Series(Seasons((1, 1)), (s, e) => D(2000));
        var view = View(
            new SeasonNode { Id = Guid.NewGuid(), SourceId = a.Source, SeasonNumber = 1 },
            new SeasonNode { Id = Guid.NewGuid(), SourceId = a.Source, SeasonNumber = 2 },
            Node(other.Source));

        var entries = Engine.Build(view, TimelineOrder.Chronological, lib);

        var season2 = entries.Where(e => e.SeasonKey == 2).ToList();
        Assert.All(season2, e => Assert.Equal((DateSource.Inherited, D(2001, 1, 2)), (e.Source, e.Date)));
        Assert.Equal([other.Ids[(1, 1)], a.Ids[(1, 1)], a.Ids[(1, 2)], a.Ids[(2, 1)], a.Ids[(2, 2)]], Ids(entries));
    }

    [Fact]
    public void ItemNodesForOneItemAppearOnceAndTheFirstInViewOrderStays()
    {
        // P5-L-5: two sources (two records) for one item.
        var lib = new Lib();
        var movie = lib.Item(D(2010));
        var first = Single(lib.Source(movie));
        var second = Single(lib.Source(movie));
        var ctx = new ViewContext(View(first, second), lib);

        Assert.False(ctx.IsDuplicate(first));
        Assert.True(ctx.IsDuplicate(second));
        Assert.Equal([movie], Ids(Engine.Build(ctx, TimelineOrder.Manual)));
    }

    [Fact]
    public void AHiddenFirstNodeDoesNotMakeTheLaterOneADuplicate()
    {
        var lib = new Lib();
        var movie = lib.Item(D(2010));
        var first = Single(lib.Source(movie));
        var second = Single(lib.Source(movie));
        var view = View(first, second) with { SectionOverrides = [new SectionOverride { Key = new SectionKey(first.Id, null), Hidden = true }] };

        Assert.Equal([movie], Ids(Engine.Build(view, TimelineOrder.Manual, lib)));
        Assert.False(new ViewContext(view, lib).IsDuplicate(second));
    }

    [Fact]
    public void HostIsChosenPerUserFromTheFirstVisibleNodeThatShowsAnExistingSeason()
    {
        // P5-M-3.
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 2), (2, 2)), None);
        var movie = lib.Item(null);
        var series = Node(a.Source);
        var season2 = new SeasonNode { Id = Guid.NewGuid(), SourceId = a.Source, SeasonNumber = 2 };
        var item = Single(lib.Source(movie), new EpisodeAnchor(a.Source, 2, 1, AnchorPlacement.After));
        var hideSeries2 = View(series, season2, item) with { SectionOverrides = [new SectionOverride { Key = new SectionKey(series.Id, 2), Hidden = true }] };

        // The series node hides season 2, the season node shows it: the item goes to the season node.
        var host = new ViewContext(hideSeries2, lib).Host(item);
        Assert.Equal(season2.Id, host!.Value.Node.Id);

        // A season that does not exist anywhere: no host.
        var missing = Single(lib.Source(movie), new EpisodeAnchor(a.Source, 9, 1, AnchorPlacement.After));
        Assert.Null(new ViewContext(View(series, missing), lib).Host(missing));

        // An anchor series the user cannot see: no host, the item stands alone.
        var invisible = Single(lib.Source(movie), new EpisodeAnchor(lib.Hide(a.Source), 1, 1, AnchorPlacement.After));
        Assert.Null(new ViewContext(View(series, invisible), lib).Host(invisible));
    }

    [Fact]
    public void SectionHiddenWithoutASeasonHidesEverySeasonInEveryPlace()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 1), (2, 1)), None);
        var series = Node(a.Source);
        var view = View(series) with { SectionOverrides = [new SectionOverride { Key = new SectionKey(series.Id, null), Hidden = true }] };

        var ctx = new ViewContext(view, lib);

        Assert.True(ctx.IsHidden(series.Id, null));
        Assert.True(ctx.IsHidden(series.Id, 1));
        Assert.True(ctx.IsHidden(series.Id, 2));
        Assert.Empty(Engine.Build(ctx, TimelineOrder.Manual));
    }
}

/// <summary>Remediation tests through the real store, editor, projector and browser.</summary>
public sealed class RemediationTests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();
    private readonly MediaItem _kai;
    private readonly MediaItem _movie;

    public RemediationTests()
    {
        _kai = _w.Series("Kai", "1");
        _movie = _w.Library.Add("Movie", MediaKind.Movie, ids: ("Tmdb", "m"));
        _w.Users.AddSeasons(_kai.Id, 1, 2);
        _w.Users.Visible.Add(_movie.Id);
        _w.Users.Names[_movie.Id] = "Movie";
        _w.Users.Names[_kai.Id] = "Kai";
        Index(_kai);
    }

    public void Dispose() => _w.Dispose();

    private void Index(MediaItem series)
    {
        _w.Users.Indexes[series.Id] = _w.Users.SeasonsOf[series.Id].SelectMany(s => _w.Users.EpisodesOf[s.Id].Select(e => new EpisodeKey(e.Id, s.Id, s.IndexNumber, e.IndexNumber, null))).ToList();
        _w.Users.Visible.UnionWith(_w.Users.Indexes[series.Id].Select(e => e.Id));
    }

    private async Task<StoredFranchise> Edit(StoredFranchise f, Func<FranchiseDocument, FranchiseDocument> change) => await _w.Store.UpdateAsync(f.Document.Id, f.ETag, change);

    private static AddNodeRequest Anchored(Guid item, Guid series, int season, int episode, AnchorPlacement placement = AnchorPlacement.After)
        => new("item", item, null, null, null, null, null, null, series, season, episode, placement);

    private static AddNodeRequest Item(Guid item) => new("item", item, null, null, null, null, null, null);

    private static async Task<FranchiseError> Refusal(Func<Task> action) => (await Assert.ThrowsAsync<FranchiseException>(action)).Error;

    private async Task<IReadOnlyList<SectionDto>> Sections(StoredFranchise f, bool? flat = null)
        => (await _w.Browser.SectionsAsync(User, f.Document.Id, f.Document.Views[0].Id, flat, 0, 200)).Items;

    private async Task<Page<TimelineEntryDto>> Timeline(StoredFranchise f, string? ifRevision = null)
        => await _w.Browser.TimelineAsync(User, f.Document.Id, f.Document.Views[0].Id, TimelineOrder.Manual, 0, 100, ifRevision);

    // ---- P5-H-1: seasons numbered by year

    [Fact]
    public async Task YearNumberedSeasonsOrderInFlatSectionsAndCanBeReferencedByEveryEdit()
    {
        var yearly = _w.Series("Yearly", "9");
        _w.Users.AddSeasons(yearly.Id, 2019, 2020);
        Index(yearly);
        var f = await _w.Create("F", yearly, _kai);
        var view = f.Document.Views[0].Id;
        var yearlyNode = f.Document.Views[0].Nodes[0].Id;

        var names = (await Sections(f, flat: true)).Select(s => s.Name!).ToArray();
        Assert.Equal(["Season 2019", "Season 2020", "Season 1", "Season 2"], names);

        // Season node, anchor, section override and entry override all accept the year (stored by the validator).
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("season", yearly.Id, 2020, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(_movie.Id, yearly.Id, 2019, 1, AnchorPlacement.Before), _ => true));
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(yearlyNode, 2019, "Nineteen", null, 0.5, null)));
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(yearlyNode, 2020, 1, null, true)));
        f = await Edit(f, d => _w.Views.SetAnchor(d, view, d.Views[0].Nodes.OfType<ItemNode>().Single().Id, new SetAnchorRequest(yearly.Id, 2020, 2), _ => true));

        Assert.Equal(3, f.Document.SchemaVersion);
        var timeline = await Timeline(f);
        Assert.NotEmpty(timeline.Items);
    }

    // ---- P5-M-2: one hidden rule for every presentation

    [Fact]
    public async Task HidingAWholeSeriesHidesItInFlatGroupedItemsAndTimeline()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        var node = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Item(_movie.Id), _ => true));
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(node, null, null, null, null, true)));

        Assert.Equal(["Movie"], (await Sections(f, flat: true)).Select(s => s.Name!).ToArray());
        Assert.Equal(["Movie"], (await Sections(f, flat: false)).Select(s => s.Name!).ToArray());
        Assert.Equal(FranchiseError.NotFound, await Refusal(() => _w.Browser.ItemsAsync(User, f.Document.Id, view, node, 1, 0, 50)));
        Assert.Equal(FranchiseError.NotFound, await Refusal(() => _w.Browser.ItemsAsync(User, f.Document.Id, view, node, null, 0, 50)));
        Assert.Equal([_movie.Id], (await Timeline(f)).Items.Select(e => e.Item!.Id).ToArray());
    }

    [Fact]
    public async Task HiddenGroupChildrenAreLeftOutOfTheGroupCountAndItems()
    {
        var other = _w.Library.Add("Other", MediaKind.Movie, ids: ("Tmdb", "o"));
        _w.Users.Visible.Add(other.Id);
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("group", null, null, null, "G", GroupKind.Category, null, null), _ => true));
        var group = f.Document.Views[0].Nodes.OfType<GroupNode>().Single().Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", _movie.Id, null, null, null, null, group, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", other.Id, null, null, null, null, group, null), _ => true));
        var child = f.Document.Views[0].Nodes.OfType<GroupNode>().Single().Children[0].Id;
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(child, null, null, null, null, true)));

        Assert.Equal(1, (await Sections(f)).Single(s => s.Kind == SectionKind.Group).ItemCount);
        Assert.Equal([other.Id], (await _w.Browser.ItemsAsync(User, f.Document.Id, view, group, null, 0, 50)).Items.Select(i => i.Id).ToArray());
    }

    // ---- P5-M-3: hosts by actual state

    [Fact]
    public async Task AnItemAnchoredToAMissingSeasonStaysInASectionAndInTheTimeline()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(_movie.Id, _kai.Id, 5, 1), _ => true));

        Assert.Contains(await Sections(f, flat: true), s => s.Kind == SectionKind.Item && s.Name == "Movie");
        Assert.Equal(_movie.Id, (await Timeline(f)).Items.Last().Item!.Id);
    }

    [Fact]
    public async Task AnItemAnchoredToAnInvisibleSeriesStillShowsInSectionsForThatUser()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(_movie.Id, _kai.Id, 1, 1), _ => true));
        _w.Users.Visible.Remove(_kai.Id);

        Assert.Equal(["Movie"], (await Sections(f, flat: true)).Select(s => s.Name!).ToArray());
        Assert.Equal([_movie.Id], (await Timeline(f)).Items.Select(e => e.Item!.Id).ToArray());
    }

    [Fact]
    public async Task AnAnchoredItemFollowsASeasonThatAnotherNodeShows()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        var series = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("season", _kai.Id, 2, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(_movie.Id, _kai.Id, 2, 1), _ => true));
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(series, 2, null, null, null, true)));
        var seasonNode = f.Document.Views[0].Nodes.OfType<SeasonNode>().Single().Id;

        var items = (await _w.Browser.ItemsAsync(User, f.Document.Id, view, seasonNode, null, 0, 50)).Items.Select(i => i.Id).ToList();

        Assert.Contains(_movie.Id, items);
        Assert.DoesNotContain(await Sections(f, flat: true), s => s.Kind == SectionKind.Item);
    }

    // ---- P5-M-4: no incidental migration

    [Fact]
    public async Task RecordingTheCollectionKeepsTheLowestSchemaAndAFileAnOldBuildCanRead()
    {
        var f = await _w.Create("F", _kai);
        Assert.Equal(1, f.Document.SchemaVersion);

        await _w.Projector.SyncAsync(f.Document.Id);
        var recorded = (await _w.Store.GetAsync(f.Document.Id))!;
        var raw = JsonNode.Parse(File.ReadAllText(_w.MainFile(f.Document.Id)))!;

        Assert.NotNull(recorded.Document.CollectionId);
        Assert.Equal(1, recorded.Document.SchemaVersion);
        // Exactly the members a 0.1.0.0 build knows: it rejects anything else (UnmappedMemberHandling.Disallow).
        Assert.Equal(["collectionId", "id", "name", "revision", "schemaVersion", "sources", "views"], raw.AsObject().Select(p => p.Key).Order().ToArray());
        Assert.Equal(["id", "name", "nodes", "presentation", "sectionOverrides"], raw["views"]![0]!.AsObject().Select(p => p.Key).Order().ToArray());
    }

    [Fact]
    public async Task ReconciliationRecreatingADeletedCollectionDoesNotMigrateTheFile()
    {
        var f = await _w.Create("F", _kai);
        await _w.Projector.SyncAsync(f.Document.Id);
        _w.Collections.Sets.Clear(); // The BoxSet was deleted in Jellyfin.

        await _w.Reconciler.RunAsync();

        Assert.Equal(1, (await _w.Store.GetAsync(f.Document.Id))!.Document.SchemaVersion);
    }

    [Fact]
    public async Task ImportRestoresEachFranchiseAtItsOwnLowestSchema()
    {
        var plain = await _w.Create("Plain", _kai);
        var rich = await _w.Create("Rich", _kai);
        rich = await Edit(rich, d => _w.Views.AddNode(d, d.Views[0].Id, Anchored(_movie.Id, _kai.Id, 1, 1), _ => true));
        var backup = new BackupService(_w.Store);
        var export = await backup.ExportAsync();
        await _w.Store.DeleteAsync(plain.Document.Id, plain.ETag);
        await _w.Store.DeleteAsync(rich.Document.Id, rich.ETag);

        var result = await backup.ImportAsync(export);

        Assert.Equal(2, result.Restored.Count);
        Assert.Equal(1, (await _w.Store.GetAsync(plain.Document.Id))!.Document.SchemaVersion);
        Assert.Equal(3, (await _w.Store.GetAsync(rich.Document.Id))!.Document.SchemaVersion);
        Assert.DoesNotContain("\"ordering\"", File.ReadAllText(_w.MainFile(plain.Document.Id)));
    }

    [Fact]
    public async Task ARemovedFeatureLowersTheSchemaAgain()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(_movie.Id, _kai.Id, 1, 1), _ => true));
        Assert.Equal(3, f.Document.SchemaVersion);

        f = await Edit(f, d => _w.Views.ClearAnchor(d, view, d.Views[0].Nodes.OfType<ItemNode>().Single().Id));

        Assert.Equal(2, f.Document.SchemaVersion); // An item node still needs 2.
    }

    // ---- P5-M-5: unnumbered seasons

    [Fact]
    public async Task UnnumberedSeasonsCannotBeReferencedByNewEditsButExistingOnesCanBeRemoved()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        var node = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Item(_movie.Id), _ => true));
        var item = f.Document.Views[0].Nodes.OfType<ItemNode>().Single().Id;

        await Assert.ThrowsAsync<FranchiseException>(() => Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("season", _kai.Id, -1, null, null, null, null, null), _ => true)));
        await Assert.ThrowsAsync<FranchiseException>(() => Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(node, -1, null, null, 1.0, null))));
        await Assert.ThrowsAsync<FranchiseException>(() => Edit(f, d => _w.Views.SetAnchor(d, view, item, new SetAnchorRequest(_kai.Id, -1, 1), _ => true)));
        await Assert.ThrowsAsync<FranchiseException>(() => Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(node, -1, 1, null, true))));
        await Assert.ThrowsAsync<FranchiseException>(() => Edit(f, d => _w.Views.AddNode(d, view, Anchored(_movie.Id, _kai.Id, -2, 1), _ => true)));

        // A reference that already exists (stored by an earlier build) keeps loading and can still be cleared.
        var legacy = f.Document with
        {
            Views = [f.Document.Views[0] with { SectionOverrides = [new SectionOverride { Key = new SectionKey(node, -1), Position = 2 }] }]
        };
        f = await Edit(f, _ => legacy);
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(node, -1, null, null, null, null)));
        Assert.Empty(f.Document.Views[0].SectionOverrides);
    }

    // ---- P5-M-6: revisions and stale pages

    [Fact]
    public async Task APageFromBeforeAnEditOrLibraryChangeIsRefusedAsStale()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        var first = await Timeline(f);
        var sections = await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 2);
        Assert.False(string.IsNullOrEmpty(first.Revision));
        Assert.Equal(first.Revision, sections.Revision);

        // The same state: accepted.
        Assert.Equal(first.Revision, (await Timeline(f, first.Revision)).Revision);

        // A library change (a scan, an account change).
        _w.Users.LibraryChanges++;
        Assert.Equal(FranchiseError.PreconditionFailed, await Refusal(() => Timeline(f, first.Revision)));
        Assert.Equal(FranchiseError.PreconditionFailed, await Refusal(() => _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 2, 2, sections.Revision)));

        // A document edit.
        var reload = await Timeline(f);
        f = await Edit(f, d => _w.Views.UpdateView(d, d.Views[0].Id, new UpdateViewRequest("Renamed", null)));
        Assert.Equal(FranchiseError.PreconditionFailed, await Refusal(() => Timeline(f, reload.Revision)));
        Assert.NotEqual(reload.Revision, (await Timeline(f)).Revision);
    }

    [Fact]
    public async Task NextCarriesTheRevisionItsIndexBelongsTo()
    {
        var f = await _w.Create("F", _kai);

        var next = (await _w.Browser.NextAsync(User, f.Document.Id, f.Document.Views[0].Id, TimelineOrder.Manual))!;

        Assert.Equal((await Timeline(f)).Revision, next.Revision);
        Assert.Equal(0, next.Index);
    }

    // ---- P5-L-1 / P5-L-2: no entry without an item

    [Fact]
    public async Task EntriesTheUserCanNoLongerSeeAreLeftOutOfTimelineAndNext()
    {
        var f = await _w.Create("F", _kai);
        var hidden = _w.Users.Indexes[_kai.Id][0].Id; // The cached index still holds it; access changed since.
        _w.Users.Visible.Remove(hidden);

        var page = await Timeline(f);
        var next = (await _w.Browser.NextAsync(User, f.Document.Id, f.Document.Views[0].Id, TimelineOrder.Manual))!;

        Assert.DoesNotContain(page.Items, e => e.Item!.Id == hidden || e.Item is null);
        Assert.Equal(5, page.Items.Count);
        Assert.NotNull(next.Item);
        Assert.NotEqual(hidden, next.Item!.Id);
    }

    // ---- P5-L-5: duplicates by resolved identity

    [Fact]
    public async Task TwoSourcesForOneItemShowOnceInSectionsAndTimelineAndCannotBeAddedAgain()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Item(_movie.Id), _ => true));
        var node = f.Document.Views[0].Nodes.OfType<ItemNode>().Single();

        // A legacy document: a second source record for the same movie, with its own item node.
        var extra = new FranchiseSource { Id = Guid.NewGuid(), Ref = f.Document.Sources.Single(s => s.Id == node.SourceId).Ref };
        f = await Edit(f, d => d with
        {
            Sources = [.. d.Sources, extra],
            Views = [d.Views[0] with { Nodes = [.. d.Views[0].Nodes, new ItemNode { Id = Guid.NewGuid(), SourceId = extra.Id, Category = EntryCategory.Movie }] }]
        });

        Assert.Single(await Sections(f, flat: true), s => s.Kind == SectionKind.Item);
        Assert.Single((await Timeline(f)).Items, e => e.Item!.Id == _movie.Id);
        Assert.Equal(FranchiseError.Invalid, await Refusal(() => Edit(f, d => _w.Views.AddNode(d, view, Item(_movie.Id), _ => true))));
    }

    // ---- P5-L-7: partial anchors

    [Fact]
    public async Task PartialAnchorsAreRejectedNotIgnored()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        var partials = new[]
        {
            new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null, null, 1, 1, null),
            new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null, null, null, null, AnchorPlacement.Before),
            new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null, _kai.Id, 1, null, null),
            new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null, _kai.Id, null, 1, null),
            new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null, null, 1, null, null)
        };

        foreach (var request in partials)
        {
            Assert.Equal(FranchiseError.Invalid, await Refusal(() => Edit(f, d => _w.Views.AddNode(d, view, request, _ => true))));
        }

        // Complete (placement is optional) and none at all are fine.
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null, _kai.Id, 1, 1, null), _ => true));
        Assert.Equal(AnchorPlacement.After, f.Document.Views[0].Nodes.OfType<ItemNode>().Single().Anchor!.Placement);
    }

    // ---- P5-Q-1: anchor-only series are not collection members

    [Fact]
    public async Task ASeriesThatIsOnlyAnAnchorTargetIsNotAddedToTheCollection()
    {
        var other = _w.Series("Other", "7");
        _w.Users.AddSeasons(other.Id, 1);
        Index(other);
        var f = await _w.Create("F", _kai);
        f = await Edit(f, d => _w.Views.AddNode(d, d.Views[0].Id, Anchored(_movie.Id, other.Id, 1, 1), _ => true));
        Assert.Contains(f.Document.Sources, s => s.Ref.LastItemId == other.Id); // Kept: the anchor needs it.

        var result = await _w.Projector.SyncAsync(f.Document.Id);

        Assert.Equal(ProjectionStatus.InSync, result.Status);
        Assert.Equal(new[] { _kai.Id, _movie.Id }.Order(), Assert.Single(_w.Collections.Sets.Values).MemberIds.Order());
    }

    [Fact]
    public async Task ASeriesThatIsAlsoListedStaysAMemberEvenIfAnAnchorUsesIt()
    {
        var f = await _w.Create("F", _kai);
        f = await Edit(f, d => _w.Views.AddNode(d, d.Views[0].Id, Anchored(_movie.Id, _kai.Id, 1, 1), _ => true));

        await _w.Projector.SyncAsync(f.Document.Id);

        Assert.Equal(new[] { _kai.Id, _movie.Id }.Order(), Assert.Single(_w.Collections.Sets.Values).MemberIds.Order());
    }
}
