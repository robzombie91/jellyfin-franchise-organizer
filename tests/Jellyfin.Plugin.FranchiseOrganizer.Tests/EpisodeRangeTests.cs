using System.Text.Json.Nodes;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Model.Dto;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Season entries limited to a range of episodes: splitting a season around other entries, and interleaving series episode by episode.</summary>
public sealed class EpisodeRangeTests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private static readonly TimelineEngine Engine = new();
    private readonly World _w = new();
    private readonly MediaItem _show;
    private readonly MediaItem _other;
    private readonly MediaItem _movie;

    public EpisodeRangeTests()
    {
        _show = _w.Series("Show", "1");
        _other = _w.Series("Other", "2");
        _movie = _w.Library.Add("Movie", MediaKind.Movie, ids: ("Tmdb", "m"));
        Seasons(_show, "Show");
        Seasons(_other, "Other");
        _w.Users.Visible.Add(_movie.Id);
        _w.Users.Names[_movie.Id] = "Movie";
    }

    public void Dispose() => _w.Dispose();

    // Two seasons of six episodes each, with the timeline index to match.
    private void Seasons(MediaItem series, string name)
    {
        var users = _w.Users;
        users.Visible.Add(series.Id);
        users.Names[series.Id] = name;
        users.SeasonsOf[series.Id] = new[] { 1, 2 }.Select(n => new BaseItemDto { Id = Guid.NewGuid(), Name = $"Season {n}", IndexNumber = n }).ToList();
        foreach (var season in users.SeasonsOf[series.Id])
        {
            users.EpisodesOf[season.Id] = Enumerable.Range(1, 6).Select(e => new BaseItemDto { Id = Guid.NewGuid(), Name = $"{name} S{season.IndexNumber}E{e}", IndexNumber = e }).ToList();
        }

        users.Indexes[series.Id] = users.SeasonsOf[series.Id].SelectMany(s => users.EpisodesOf[s.Id].Select(e => new EpisodeKey(e.Id, s.Id, s.IndexNumber, e.IndexNumber, null))).ToList();
        foreach (var e in users.Indexes[series.Id]) { users.Visible.Add(e.Id); users.Names[e.Id] = users.EpisodesOf[e.SeasonId].First(x => x.Id == e.Id).Name; }
    }

    private Guid Episode(MediaItem series, int season, int episode) => _w.Users.Indexes[series.Id].First(e => e.Season == season && e.Episode == episode).Id;

    private Guid[] Episodes(MediaItem series, int season, int from, int to) => Enumerable.Range(from, to - from + 1).Select(e => Episode(series, season, e)).ToArray();

    private async Task<StoredFranchise> Edit(StoredFranchise f, Func<FranchiseDocument, FranchiseDocument> change) => await _w.Store.UpdateAsync(f.Document.Id, f.ETag, change);

    private static AddNodeRequest Season(Guid series, int season, int? first = null, int? last = null, int? index = null)
        => new("season", series, season, null, null, null, null, index, FirstEpisode: first, LastEpisode: last);

    // A franchise whose only order is empty, so every test builds the order it needs.
    private async Task<StoredFranchise> Empty()
    {
        var f = await _w.Create("F", _show, _other);
        var view = f.Document.Views[0];
        return await Edit(f, d => d with { Views = [view with { Nodes = [] }] });
    }

    private async Task<Guid[]> Timeline(StoredFranchise f)
        => (await _w.Browser.TimelineAsync(User, f.Document.Id, f.Document.Views[0].Id, TimelineOrder.Manual, 0, 500)).Items.Select(e => e.Item!.Id).ToArray();

    [Fact]
    public void IncludesUsesTheFilesFirstNumberAndLeavesUnnumberedEpisodesToWholeSeasons()
    {
        var whole = new SeasonNode { Id = Guid.NewGuid(), SourceId = Guid.NewGuid(), SeasonNumber = 1 };
        var range = whole with { FirstEpisode = 3, LastEpisode = 5 };
        Assert.False(whole.IsRanged);
        Assert.True(range.IsRanged);
        Assert.True(whole.Includes(null));
        Assert.False(range.Includes(null));
        Assert.Equal([false, true, true, true, false], new int?[] { 2, 3, 4, 5, 6 }.Select(range.Includes).ToArray());
        Assert.True((whole with { FirstEpisode = 4 }).Includes(99));
        Assert.False((whole with { LastEpisode = 4 }).Includes(5));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(1, 12, true)]
    [InlineData(5, 5, true)]
    [InlineData(0, null, true)]
    [InlineData(null, 7, true)]
    [InlineData(8, 7, false)]
    [InlineData(-1, 3, false)]
    [InlineData(1, 100000, false)]
    public void RangesAreValidatedLikeEpisodeNumbers(int? first, int? last, bool valid) => Assert.Equal(valid, DocumentValidator.ValidRange(first, last));

    [Fact]
    public async Task ASeasonSplitAroundAMovieKeepsEveryEpisodeOnceInOrder()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 1, 3), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 4, null), _ => true));

        Guid[] expected = [.. Episodes(_show, 1, 1, 3), _movie.Id, .. Episodes(_show, 1, 4, 6)];
        Assert.Equal(expected, await Timeline(f));
    }

    [Fact]
    public async Task TwoSeriesInterleaveByRange()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, null, 2), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_other.Id, 1, 1, 3), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 3, 6), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_other.Id, 1, 4, null), _ => true));

        Guid[] expected = [.. Episodes(_show, 1, 1, 2), .. Episodes(_other, 1, 1, 3), .. Episodes(_show, 1, 3, 6), .. Episodes(_other, 1, 4, 6)];
        Assert.Equal(expected, await Timeline(f));
    }

    [Fact]
    public async Task SectionsAreNamedByTheirRangeAndListOnlyTheirEpisodes()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 1, 2), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 3, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 2, 4, 4), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 2, null, 3), _ => true));

        var sections = (await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items;
        Assert.Equal(["Season 1 · Episodes 1–2", "Season 1 · Episodes 3 onwards", "Season 2 · Episode 4", "Season 2 · Episodes up to 3"], sections.Select(s => s.Name!).ToArray());
        Assert.Equal([2, 4, 1, 3], sections.Select(s => s.ItemCount).ToArray());
        Assert.All(sections, s => Assert.StartsWith("Season", s.NativeName));

        var first = await _w.Browser.ItemsAsync(User, f.Document.Id, view, sections[0].NodeId, null, 0, 50);
        Assert.Equal(Episodes(_show, 1, 1, 2), first.Items.Select(i => i.Id).ToArray());
        var rest = await _w.Browser.ItemsAsync(User, f.Document.Id, view, sections[1].NodeId, null, 0, 50);
        Assert.Equal(Episodes(_show, 1, 3, 6), rest.Items.Select(i => i.Id).ToArray());
        Assert.Equal(4, rest.TotalRecordCount);
    }

    [Fact]
    public async Task ARenamedSectionKeepsItsOwnNameWithoutTheRange()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 1, 2), _ => true));
        var node = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(node, null, "Prologue", null, null, null)));

        Assert.Equal("Prologue", Assert.Single((await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items).Name);
    }

    [Fact]
    public async Task OverlappingRangesShowAnEpisodeOnceInTheFirstEntry()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 1, 4), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 3, 6), _ => true));

        Assert.Equal(Episodes(_show, 1, 1, 6), await Timeline(f));
    }

    [Fact]
    public void AMultiEpisodeFileBelongsToTheRangeOfItsFirstNumber()
    {
        var lib = new Lib();
        var s = lib.Series([(1, 6)], (_, _) => null);
        lib.Widen(s.Item, s.Ids[(1, 3)], 4);
        lib.Remove(s.Item, s.Ids[(1, 4)]);
        var first = new SeasonNode { Id = Guid.NewGuid(), SourceId = s.Source, SeasonNumber = 1, LastEpisode = 3 };
        var second = new SeasonNode { Id = Guid.NewGuid(), SourceId = s.Source, SeasonNumber = 1, FirstEpisode = 4 };
        var view = new FranchiseView { Id = Guid.NewGuid(), Name = "v", Presentation = Presentation.Flat, Nodes = [first, second], SectionOverrides = [] };

        var entries = Engine.Build(view, TimelineOrder.Manual, lib);

        Assert.Equal([s.Ids[(1, 1)], s.Ids[(1, 2)], s.Ids[(1, 3)], s.Ids[(1, 5)], s.Ids[(1, 6)]], entries.Select(e => e.ItemId).ToArray());
        Assert.Equal([first.Id, first.Id, first.Id, second.Id, second.Id], entries.Select(e => e.SectionNodeId).ToArray());
    }

    [Fact]
    public void AnAnchoredItemJoinsTheRangeThatHoldsItsEpisode()
    {
        var lib = new Lib();
        var s = lib.Series([(1, 6)], (_, _) => null);
        var movie = lib.Item(null);
        var first = new SeasonNode { Id = Guid.NewGuid(), SourceId = s.Source, SeasonNumber = 1, LastEpisode = 3 };
        var second = new SeasonNode { Id = Guid.NewGuid(), SourceId = s.Source, SeasonNumber = 1, FirstEpisode = 4 };
        var before4 = new ItemNode { Id = Guid.NewGuid(), SourceId = lib.Source(movie), Anchor = new EpisodeAnchor(s.Source, 1, 4, AnchorPlacement.Before) };
        var view = new FranchiseView { Id = Guid.NewGuid(), Name = "v", Presentation = Presentation.Flat, Nodes = [first, second, before4], SectionOverrides = [] };

        var entries = Engine.Build(view, TimelineOrder.Manual, lib);

        var placed = entries.Single(e => e.ItemId == movie);
        Assert.Equal(second.Id, placed.SectionNodeId);
        Assert.Equal([s.Ids[(1, 1)], s.Ids[(1, 2)], s.Ids[(1, 3)], movie, s.Ids[(1, 4)], s.Ids[(1, 5)], s.Ids[(1, 6)]], entries.Select(e => e.ItemId).ToArray());

        // An open-ended range holds every later number; an anchor no range holds still finds a place: the first entry of that season.
        var after9 = before4 with { Anchor = new EpisodeAnchor(s.Source, 1, 9, AnchorPlacement.After) };
        Assert.Equal(second.Id, new ViewContext(view with { Nodes = [first, second, after9] }, lib).Host(after9)!.Value.Node.Id);
        var closed = second with { LastEpisode = 5 };
        Assert.Equal(first.Id, new ViewContext(view with { Nodes = [first, closed, after9] }, lib).Host(after9)!.Value.Node.Id);
    }

    [Fact]
    public async Task RangesAreSetChangedAndClearedAndTheSchemaFollows()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1), _ => true));
        var node = f.Document.Views[0].Nodes[0].Id;
        Assert.Equal(2, f.Document.SchemaVersion);
        Assert.DoesNotContain("firstEpisode", File.ReadAllText(_w.MainFile(f.Document.Id)));

        f = await Edit(f, d => _w.Views.SetEpisodeRange(d, view, node, new SetEpisodeRangeRequest(2, 5)));
        var ranged = Assert.IsType<SeasonNode>(f.Document.Views[0].Nodes[0]);
        Assert.Equal((2, 5), (ranged.FirstEpisode, ranged.LastEpisode));
        Assert.Equal(4, f.Document.SchemaVersion);
        var json = JsonNode.Parse(File.ReadAllText(_w.MainFile(f.Document.Id)))!;
        Assert.Equal(2, (int)json["views"]![0]!["nodes"]![0]!["firstEpisode"]!);
        Assert.Equal(Episodes(_show, 1, 2, 5), await Timeline(f));

        // Reloaded from disk by a fresh store, the range is intact.
        var reloaded = (await _w.NewStore().GetAsync(f.Document.Id))!.Document;
        Assert.Equal((2, 5), (((SeasonNode)reloaded.Views[0].Nodes[0]).FirstEpisode, ((SeasonNode)reloaded.Views[0].Nodes[0]).LastEpisode));

        f = await Edit(f, d => _w.Views.SetEpisodeRange(d, view, node, new SetEpisodeRangeRequest(null, null)));
        Assert.False(((SeasonNode)f.Document.Views[0].Nodes[0]).IsRanged);
        Assert.Equal(2, f.Document.SchemaVersion);
        Assert.DoesNotContain("firstEpisode", File.ReadAllText(_w.MainFile(f.Document.Id)));
    }

    [Fact]
    public async Task BadRangesAndRepeatsAreRefusedWithAReason()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 1, 3), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("series", _other.Id, null, null, null, null, null, null), _ => true));
        var doc = f.Document;
        var season = doc.Views[0].Nodes[0].Id;
        var series = doc.Views[0].Nodes[1].Id;

        string Refused(Func<FranchiseDocument> act) => Assert.Throws<FranchiseException>(act).Message;

        Assert.Contains("first episode cannot come after the last", Refused(() => _w.Views.AddNode(doc, view, Season(_show.Id, 1, 5, 2), _ => true)));
        Assert.Contains("same range", Refused(() => _w.Views.AddNode(doc, view, Season(_show.Id, 1, 1, 3), _ => true)));
        Assert.Contains("Only a season entry", Refused(() => _w.Views.AddNode(doc, view, new AddNodeRequest("series", _show.Id, null, null, null, null, null, null, FirstEpisode: 1), _ => true)));
        Assert.Contains("Only a season entry", Refused(() => _w.Views.SetEpisodeRange(doc, view, series, new SetEpisodeRangeRequest(1, 2))));
        Assert.Contains("numbers from 0", Refused(() => _w.Views.SetEpisodeRange(doc, view, season, new SetEpisodeRangeRequest(-3, 2))));

        // A second, different range of the same season is fine; making it equal to the first is not.
        var two = _w.Views.AddNode(doc, view, Season(_show.Id, 1, 4, null), _ => true);
        var added = two.Views[0].Nodes[^1].Id;
        Assert.Contains("same range", Refused(() => _w.Views.SetEpisodeRange(two, view, added, new SetEpisodeRangeRequest(1, 3))));

        // The validator refuses a reversed range written by hand.
        var bad = doc with { Views = [doc.Views[0] with { Nodes = [((SeasonNode)doc.Views[0].Nodes[0]) with { FirstEpisode = 9, LastEpisode = 1 }] }] };
        Assert.Equal("invalid node", DocumentValidator.Validate(bad with { Revision = 1 }, doc.Id));
    }

    [Fact]
    public async Task ADraftSplitsASeasonInTwoStepsAndSavesAtomically()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1), _ => true));
        var node = f.Document.Views[0].Nodes[0].Id;
        var drafts = new DraftService(_w.Views);
        DraftOperation[] split =
        [
            new() { Op = "setEpisodeRange", ViewId = view, NodeId = node, LastEpisode = 3 },
            new() { Op = "addNode", ViewId = view, NodeId = Guid.NewGuid(), Type = "season", ItemId = _show.Id, SeasonNumber = 1, FirstEpisode = 4, Index = 1 },
            new() { Op = "addNode", ViewId = view, NodeId = Guid.NewGuid(), Type = "item", ItemId = _movie.Id, Index = 1 }
        ];

        var applied = drafts.Apply(f.Document, split, _ => true, skipInvalid: false);

        Assert.Empty(applied.Failures);
        Assert.Null(applied.Invalid);
        f = await Edit(f, _ => applied.Document);
        Assert.Equal(4, f.Document.SchemaVersion);
        Guid[] expected = [.. Episodes(_show, 1, 1, 3), _movie.Id, .. Episodes(_show, 1, 4, 6)];
        Assert.Equal(expected, await Timeline(f));
    }

    [Fact]
    public async Task ARangeThatHoldsNoEpisodesIsReportedAsAWarning()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 30, 40), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 2, 1, 2), _ => true));
        var diagnostics = new DraftDiagnostics(_w.Browser, _w.Resolver, _w.Users);

        var problems = diagnostics.Analyze(User, f.Document).Where(p => p.Code == "RangeEmpty").ToList();

        var problem = Assert.Single(problems);
        Assert.Equal("warning", problem.Severity);
        Assert.Equal(f.Document.Views[0].Nodes[0].Id, problem.NodeId);
        Assert.Contains("episodes 30–40", problem.Message);
    }

    [Fact]
    public async Task ASeriesEntrySplitIntoSeasonsKeepsItsSettingsAndPlacedItems()
    {
        // The operations the editor's "Split into seasons" sends (seriesToSeasonsOps in draft.js), applied by the real draft service.
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("series", _show.Id, null, null, null, null, null, null), _ => true));
        var series = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null, _show.Id, 1, 3), _ => true));
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(series, 2, "Arc Two", null, null, null)));
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(series, 1, 5, null, true)));
        Guid one = Guid.NewGuid(), two = Guid.NewGuid();
        DraftOperation[] ops =
        [
            new() { Op = "addNode", ViewId = view, NodeId = one, Type = "season", ItemId = _show.Id, SeasonNumber = 1, Index = 0 },
            new() { Op = "addNode", ViewId = view, NodeId = two, Type = "season", ItemId = _show.Id, SeasonNumber = 2, Index = 1 },
            new() { Op = "setEntryOverride", ViewId = view, NodeId = one, Season = 1, Episode = 5, Hidden = true },
            new() { Op = "setOverride", ViewId = view, NodeId = two, DisplayName = "Arc Two", Hidden = false },
            new() { Op = "removeNode", ViewId = view, NodeId = series }
        ];

        var applied = new DraftService(_w.Views).Apply(f.Document, ops, _ => true, skipInvalid: false);

        Assert.Empty(applied.Failures);
        Assert.Null(applied.Invalid);
        f = await Edit(f, _ => applied.Document);
        Assert.Equal([one, two], f.Document.Views[0].Nodes.OfType<SeasonNode>().Select(n => n.Id).ToArray());
        Guid[] expected = [.. Episodes(_show, 1, 1, 3), _movie.Id, Episode(_show, 1, 4), Episode(_show, 1, 6), .. Episodes(_show, 2, 1, 6)];
        Assert.Equal(expected, await Timeline(f));
        var sections = (await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items;
        Assert.Equal(["Season 1", "Arc Two"], sections.Select(s => s.Name!).ToArray());
    }

    [Fact]
    public async Task EachPartOfASplitSeasonCountsItsOwnUnwatchedEpisodes()
    {
        var f = await Empty();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 1, 3), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 1, 4, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, Season(_show.Id, 2), _ => true));
        // Jellyfin's season item says what the whole season says: 6 episodes, 4 unwatched (episodes 1 and 2 are watched).
        var native = _w.Users.SeasonsOf[_show.Id][0];
        native.UserData = new UserItemDataDto { Key = "k", UnplayedItemCount = 4, Played = false };
        native.ChildCount = 6;
        native.ImageTags = new Dictionary<MediaBrowser.Model.Entities.ImageType, string> { [MediaBrowser.Model.Entities.ImageType.Primary] = "tag" };
        native.Type = global::Jellyfin.Data.Enums.BaseItemKind.Season;
        _w.Users.Played.UnionWith([Episode(_show, 1, 1), Episode(_show, 1, 2)]);

        var sections = (await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items;

        Assert.Equal((1, false, 3), (sections[0].Item!.UserData!.UnplayedItemCount, sections[0].Item!.UserData!.Played, sections[0].Item!.ChildCount));
        Assert.Equal((3, false, 3), (sections[1].Item!.UserData!.UnplayedItemCount, sections[1].Item!.UserData!.Played, sections[1].Item!.ChildCount));
        Assert.Equal("tag", sections[0].Item!.ImageTags![MediaBrowser.Model.Entities.ImageType.Primary]);
        Assert.Equal(global::Jellyfin.Data.Enums.BaseItemKind.Season, sections[0].Item!.Type);
        Assert.Equal(native.Id, sections[1].Item!.Id);
        // Jellyfin's own item is not changed, and a whole season keeps it as it is.
        Assert.Equal(4, native.UserData.UnplayedItemCount);
        Assert.Null(sections[2].Item!.UserData);

        // Every episode of the first part watched: that part shows as watched.
        _w.Users.Played.Add(Episode(_show, 1, 3));
        _w.Users.LibraryChanges++;
        var again = (await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items;
        Assert.Equal((0, true), (again[0].Item!.UserData!.UnplayedItemCount, again[0].Item!.UserData!.Played));
    }

    [Fact]
    public void DuplicatingAViewCarriesItsRanges()
    {
        var source = Guid.NewGuid();
        var doc = new FranchiseDocument
        {
            SchemaVersion = 4, Id = Guid.NewGuid(), Revision = 1, Name = "F",
            Sources = [new FranchiseSource { Id = source, Ref = new MediaRef { Kind = MediaKind.Series, LastItemId = _show.Id, ProviderIds = new Dictionary<string, string>() } }],
            Views = [new FranchiseView { Id = Guid.NewGuid(), Name = "A", Presentation = Presentation.Flat, SectionOverrides = [], Nodes = [new SeasonNode { Id = Guid.NewGuid(), SourceId = source, SeasonNumber = 1, FirstEpisode = 2, LastEpisode = 4 }] }]
        };

        var copied = _w.Views.CreateView(doc, new CreateViewRequest("B", null, doc.Views[0].Id));

        var node = Assert.IsType<SeasonNode>(Assert.Single(copied.Views[1].Nodes));
        Assert.Equal((2, 4), (node.FirstEpisode, node.LastEpisode));
        Assert.NotEqual(doc.Views[0].Nodes[0].Id, node.Id);
    }
}
