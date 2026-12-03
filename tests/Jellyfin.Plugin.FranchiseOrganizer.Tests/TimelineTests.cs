using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>An in-memory library for the engine: series with seasons and dated episodes, and standalone items.</summary>
internal sealed class Lib : ITimelineSource
{
    private readonly Dictionary<Guid, Guid> _items = [];
    private readonly Dictionary<Guid, List<EpisodeKey>> _episodes = [];
    private readonly Dictionary<Guid, List<SeasonInfo>> _seasons = [];
    private readonly Dictionary<Guid, DateTime?> _dates = [];
    private readonly HashSet<Guid> _hidden = [];

    public Guid Source(Guid item) { var s = Guid.NewGuid(); _items[s] = item; return s; }

    public Guid Hide(Guid source) { _hidden.Add(source); return source; }

    /// <summary>A series with the given episodes per season (null season = unnumbered), dated by the function.</summary>
    public (Guid Item, Guid Source, Dictionary<(int?, int), Guid> Ids) Series(IEnumerable<(int? Number, int Count)> seasons, Func<int?, int, DateTime?> date)
    {
        var item = Guid.NewGuid();
        var ids = new Dictionary<(int?, int), Guid>();
        _seasons[item] = [];
        _episodes[item] = [];
        foreach (var (number, count) in seasons)
        {
            var seasonId = Guid.NewGuid();
            _seasons[item].Add(new SeasonInfo(seasonId, number));
            for (var e = 1; e <= count; e++)
            {
                var id = Guid.NewGuid();
                ids[(number, e)] = id;
                _episodes[item].Add(new EpisodeKey(id, seasonId, number, e, date(number, e)));
            }
        }

        return (item, Source(item), ids);
    }

    /// <summary>Makes an episode a multi-episode file covering up to <paramref name="end"/>.</summary>
    public void Widen(Guid item, Guid episode, int end)
    {
        var list = _episodes[item];
        var at = list.FindIndex(e => e.Id == episode);
        list[at] = list[at] with { EpisodeEnd = end };
    }

    /// <summary>Removes an episode (the one a multi-episode file absorbed).</summary>
    public void Remove(Guid item, Guid episode) => _episodes[item].RemoveAll(e => e.Id == episode);

    /// <summary>Adds an episode at the end of the index, as Jellyfin's sort would return it.</summary>
    public Guid Append(Guid item, int? season, int episode, Guid? id = null)
    {
        id ??= Guid.NewGuid();
        _episodes[item].Add(new EpisodeKey(id.Value, _seasons[item].First(s => s.Number == season).Id, season, episode, null));
        return id.Value;
    }

    public Guid Item(DateTime? date)
    {
        var id = Guid.NewGuid();
        _dates[id] = date;
        return id;
    }

    public Guid? VisibleItem(Guid sourceId) => _hidden.Contains(sourceId) || !_items.TryGetValue(sourceId, out var item) ? null : item;

    public IReadOnlyList<SeasonInfo> Seasons(Guid seriesItem) => _seasons.GetValueOrDefault(seriesItem) ?? [];

    public IReadOnlyList<EpisodeKey> Episodes(Guid seriesItem) => _episodes.GetValueOrDefault(seriesItem) ?? [];

    public DateTime? DateOf(Guid itemId) => _dates.GetValueOrDefault(itemId);

    public void Shuffle(int seed)
    {
        var random = new Random(seed);
        foreach (var key in _episodes.Keys.ToList()) { _episodes[key] = _episodes[key].OrderBy(_ => random.Next()).ToList(); }
    }
}

/// <summary>Phase 5: ordering semantics (D-033).</summary>
public sealed class TimelineTests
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

    private static DateTime? Weekly(int? season, int episode) => D(2000 + (season ?? 0), 1, 1).AddDays(episode * 7);

    [Fact]
    public void ManualOrderIsNodesThenSeasonsThenEpisodes()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 2), (2, 2)), Weekly);
        var b = lib.Series(Seasons((1, 2)), Weekly);
        var view = View(Node(a.Source), Node(b.Source));

        var entries = Engine.Build(view, TimelineOrder.Manual, lib);

        Assert.Equal([a.Ids[(1, 1)], a.Ids[(1, 2)], a.Ids[(2, 1)], a.Ids[(2, 2)], b.Ids[(1, 1)], b.Ids[(1, 2)]], Ids(entries));
    }

    [Fact]
    public void ChronologicalInterleavesSeriesAndPlacesAMovieBetweenIndividualEpisodes()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 4)), (s, e) => D(2009, e));
        var b = lib.Series(Seasons((1, 2)), (s, e) => D(2009, 1, 1).AddMonths(e).AddDays(15));
        var movie = lib.Item(D(2009, 2, 20));
        var view = View(Node(a.Source), Node(b.Source), Single(lib.Source(movie)));

        var entries = Engine.Build(view, TimelineOrder.Chronological, lib);

        // a1 Jan1(2009-01? month 1 day 1), a2 Feb 1, b1 Feb 16, movie Feb 20, a3 Mar 1, b2 Mar 16, a4 Apr 1.
        Assert.Equal([a.Ids[(1, 1)], a.Ids[(1, 2)], b.Ids[(1, 1)], movie, a.Ids[(1, 3)], b.Ids[(1, 2)], a.Ids[(1, 4)]], Ids(entries));
        Assert.All(entries, e => Assert.Equal(DateSource.Jellyfin, e.Source));
    }

    [Fact]
    public void IdenticalDatesBreakByNodeOrderThenSeasonEpisodeThenId()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 2)), (s, e) => D(2010, 1, 1));
        var b = lib.Series(Seasons((1, 2)), (s, e) => D(2010, 1, 1));
        var one = Engine.Build(View(Node(a.Source), Node(b.Source)), TimelineOrder.Chronological, lib);
        var two = Engine.Build(View(Node(b.Source), Node(a.Source)), TimelineOrder.Chronological, lib);

        Assert.Equal([a.Ids[(1, 1)], a.Ids[(1, 2)], b.Ids[(1, 1)], b.Ids[(1, 2)]], Ids(one));
        Assert.Equal([b.Ids[(1, 1)], b.Ids[(1, 2)], a.Ids[(1, 1)], a.Ids[(1, 2)]], Ids(two));

        // Two standalone items with the same date and position: the item ID decides, always the same way.
        var x = lib.Item(D(2011)); var y = lib.Item(D(2011));
        var first = Ids(Engine.Build(View(Single(lib.Source(x))), TimelineOrder.Chronological, lib));
        Assert.Single(first);
        var both = View(Single(lib.Source(x)), Single(lib.Source(y)));
        Assert.Equal([x, y], Ids(Engine.Build(both, TimelineOrder.Chronological, lib)));
    }

    [Fact]
    public void MovieOnlyViewsNeedNoSeasonsAndKeepEveryMovieInBothOrders()
    {
        var lib = new Lib();
        var returns = lib.Item(D(2006, 3, 1)); var beginning = lib.Item(D(2000, 5, 5)); var end = lib.Item(D(2012, 9, 9)); var undated = lib.Item(null);
        var view = View(Single(lib.Source(returns)), Single(lib.Source(beginning)), Single(lib.Source(end)), Single(lib.Source(undated)));

        Assert.Equal([returns, beginning, end, undated], Ids(Engine.Build(view, TimelineOrder.Manual, lib)));               // the administrator's order
        Assert.Equal([beginning, returns, end, undated], Ids(Engine.Build(view, TimelineOrder.Chronological, lib)));        // release order, undated last
        var one = View(Single(lib.Source(end)));
        Assert.Equal([end], Ids(Engine.Build(one, TimelineOrder.Manual, lib)));
        Assert.Equal([end], Ids(Engine.Build(one, TimelineOrder.Chronological, lib)));
    }

    [Fact]
    public void MissingDatesInheritFromNeighboursAndUndatedEntriesGoLast()
    {
        var lib = new Lib();
        // Episodes 2 and 3 have no date: they follow episode 1. Episode 4 has a later date. Episode 0-less lead is back-filled.
        var a = lib.Series(Seasons((1, 5)), (s, e) => e switch { 1 => null, 2 => D(2010, 1, 1), 3 => null, 4 => null, _ => D(2010, 6, 1) });
        var b = lib.Series(Seasons((1, 1)), (s, e) => D(2010, 3, 1));
        var undatedSeries = lib.Series(Seasons((1, 2)), (s, e) => null);
        var undatedMovie = lib.Item(null);
        var view = View(Node(a.Source), Node(b.Source), Node(undatedSeries.Source), Single(lib.Source(undatedMovie)));

        var entries = Engine.Build(view, TimelineOrder.Chronological, lib);

        Assert.Equal(
            [a.Ids[(1, 1)], a.Ids[(1, 2)], a.Ids[(1, 3)], a.Ids[(1, 4)], b.Ids[(1, 1)], a.Ids[(1, 5)], undatedSeries.Ids[(1, 1)], undatedSeries.Ids[(1, 2)], undatedMovie],
            Ids(entries));
        Assert.Equal([DateSource.Inherited, DateSource.Jellyfin, DateSource.Inherited, DateSource.Inherited], entries.Take(4).Select(e => e.Source).ToArray());
        Assert.All(entries.TakeLast(3), e => Assert.Equal(DateSource.None, e.Source));
    }

    [Fact]
    public void DateOverridesCorrectChronologyAndHiddenEpisodesDisappear()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 3)), (s, e) => D(2010 + e));
        var node = Node(a.Source);
        var movie = lib.Item(D(2012, 6, 1));
        var movieNode = Single(lib.Source(movie));
        var view = View(node, movieNode) with
        {
            EntryOverrides =
            [
                new EntryOverride { Key = new EntryKey(node.Id, 1, 1), Date = D(2020) },
                new EntryOverride { Key = new EntryKey(node.Id, 1, 3), Hidden = true },
                new EntryOverride { Key = new EntryKey(movieNode.Id, null, null), Date = D(2010, 6, 1) }
            ]
        };

        var entries = Engine.Build(view, TimelineOrder.Chronological, lib);

        Assert.Equal([movie, a.Ids[(1, 2)], a.Ids[(1, 1)]], Ids(entries));
        Assert.Equal([DateSource.Override, DateSource.Jellyfin, DateSource.Override], entries.Select(e => e.Source).ToArray());
        Assert.DoesNotContain(a.Ids[(1, 3)], Ids(Engine.Build(view, TimelineOrder.Manual, lib)));
    }

    [Theory]
    [InlineData(AnchorPlacement.After, 2, 2)]
    [InlineData(AnchorPlacement.Before, 2, 1)]
    public void AnchoredItemSitsBetweenIndividualEpisodes(AnchorPlacement placement, int episode, int expectedIndex)
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 4)), Weekly);
        var b = lib.Series(Seasons((1, 1)), Weekly);
        var movie = lib.Item(D(2030));
        var view = View(Node(a.Source), Node(b.Source), Single(lib.Source(movie), new EpisodeAnchor(a.Source, 1, episode, placement)));

        var entries = Engine.Build(view, TimelineOrder.Manual, lib);

        Assert.Equal(expectedIndex, Array.IndexOf(Ids(entries), movie));
        Assert.Equal(6, entries.Count);
        Assert.Equal(a.Ids[(1, 4)], entries[^2].ItemId);
        Assert.Equal(b.Ids[(1, 1)], entries[^1].ItemId);
    }

    [Fact]
    public void AnchorsUseNumbersSoMissingEpisodesAndSeasonsStillPlaceDeterministically()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 5)), Weekly);
        // Episode 3 is not in the library (removed): the item still lands after 2 and before 4.
        var lib2 = new Lib();
        var c = lib2.Series(Seasons((1, 5)), (s, e) => Weekly(s, e));
        var episodes = lib2.Episodes(c.Item).Where(e => e.Episode != 3).ToList();
        var movie = lib2.Item(null);
        var node = Node(c.Source);
        var view = View(node, Single(lib2.Source(movie), new EpisodeAnchor(c.Source, 1, 3, AnchorPlacement.After)));
        var filtered = new Filtered(lib2, c.Item, episodes);

        var entries = Engine.Build(view, TimelineOrder.Manual, filtered);

        Assert.Equal([episodes[0].Id, episodes[1].Id, movie, episodes[2].Id, episodes[3].Id], Ids(entries));

        // An anchor to a season the series does not show is still placed by number, after the last season.
        var late = View(node, Single(lib2.Source(movie), new EpisodeAnchor(c.Source, 9, 1, AnchorPlacement.After)));
        Assert.Equal(movie, Engine.Build(late, TimelineOrder.Manual, filtered)[^1].ItemId);
    }

    private sealed class Filtered(Lib inner, Guid series, List<EpisodeKey> episodes) : ITimelineSource
    {
        public Guid? VisibleItem(Guid sourceId) => inner.VisibleItem(sourceId);

        public IReadOnlyList<SeasonInfo> Seasons(Guid seriesItem) => inner.Seasons(seriesItem);

        public IReadOnlyList<EpisodeKey> Episodes(Guid seriesItem) => seriesItem == series ? episodes : inner.Episodes(seriesItem);

        public DateTime? DateOf(Guid itemId) => inner.DateOf(itemId);
    }

    [Fact]
    public void AnchoredItemsKeepTheirPlaceInChronologicalOrderAndOwnDatesWin()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 4)), (s, e) => D(2010, e));
        var undated = lib.Item(null);
        var dated = lib.Item(D(2010, 4, 15));
        var anchored = new EpisodeAnchor(a.Source, 1, 2, AnchorPlacement.After);
        var view = View(Node(a.Source), Single(lib.Source(undated), anchored), Single(lib.Source(dated), anchored));

        var entries = Engine.Build(view, TimelineOrder.Chronological, lib);

        // The undated item inherits episode 2's date and follows it; the dated one keeps its own date, after episode 4.
        Assert.Equal([a.Ids[(1, 1)], a.Ids[(1, 2)], undated, a.Ids[(1, 3)], a.Ids[(1, 4)], dated], Ids(entries));
        Assert.Equal(DateSource.Inherited, entries[2].Source);
    }

    [Fact]
    public void ItemsWithoutAnEligibleHostStandAlone()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 2), (2, 2)), Weekly);
        var other = lib.Series(Seasons((1, 1)), Weekly);
        var movie = lib.Item(null);
        var series = Node(a.Source);
        var item = Single(lib.Source(movie), new EpisodeAnchor(a.Source, 2, 1, AnchorPlacement.After));
        var hidden = View(series, item) with { SectionOverrides = [new SectionOverride { Key = new SectionKey(series.Id, 2), Hidden = true }] };

        // The only node that shows season 2 hides it: no eligible host, so the item keeps its own place (P5-M-3).
        Assert.Equal([a.Ids[(1, 1)], a.Ids[(1, 2)], movie], Ids(Engine.Build(hidden, TimelineOrder.Manual, lib)));

        // The anchor's series is not shown in this view: the item keeps its own position.
        var standalone = View(Node(other.Source), item);
        Assert.Equal([other.Ids[(1, 1)], movie], Ids(Engine.Build(standalone, TimelineOrder.Manual, lib)));
    }

    [Fact]
    public void ConflictingPositionsAreResolvedByNodeOrderThenSeasonAndDecimalsAreExact()
    {
        var lib = new Lib();
        var kai = lib.Series(Seasons((1, 1), (2, 1), (3, 1)), Weekly);
        var super = lib.Series(Seasons((1, 1), (2, 1)), Weekly);
        var kaiNode = Node(kai.Source);
        var superNode = Node(super.Source);

        FranchiseView With(params SectionOverride[] overrides) => View(kaiNode, superNode) with { SectionOverrides = overrides };

        // Seasons of a node share its index as their rank, so Super S1 at 0 ties with every Kai season: the earlier node (Kai) comes first.
        var tie = Engine.Build(With(new SectionOverride { Key = new SectionKey(superNode.Id, 1), Position = 0.0 }), TimelineOrder.Manual, lib);
        Assert.Equal([kai.Ids[(1, 1)], kai.Ids[(2, 1)], kai.Ids[(3, 1)], super.Ids[(1, 1)], super.Ids[(2, 1)]], Ids(tie));

        // 0.1 + 0.2 is not 0.3 in floating point; as decimals the position is exactly 0.3 and ties with 0.3.
        var drift = Engine.Build(With(
            new SectionOverride { Key = new SectionKey(superNode.Id, 1), Position = 0.1 + 0.2 },
            new SectionOverride { Key = new SectionKey(superNode.Id, 2), Position = 0.3 }), TimelineOrder.Manual, lib);
        Assert.Equal([kai.Ids[(1, 1)], kai.Ids[(2, 1)], kai.Ids[(3, 1)], super.Ids[(1, 1)], super.Ids[(2, 1)]], Ids(drift));

        // Overrides that sit at the very same position order by season.
        var same = Engine.Build(With(
            new SectionOverride { Key = new SectionKey(superNode.Id, 2), Position = -0.5 },
            new SectionOverride { Key = new SectionKey(superNode.Id, 1), Position = -0.5 }), TimelineOrder.Manual, lib);
        Assert.Equal([super.Ids[(1, 1)], super.Ids[(2, 1)], kai.Ids[(1, 1)], kai.Ids[(2, 1)], kai.Ids[(3, 1)]], Ids(same));
    }

    [Fact]
    public void UnnumberedSeasonsAreKeptAndOrderedAfterNumberedOnes()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((null, 2), (1, 1), (0, 1)), (s, e) => null);
        var view = View(Node(a.Source));

        var entries = Engine.Build(view, TimelineOrder.Manual, lib);

        Assert.Equal([a.Ids[(0, 1)], a.Ids[(1, 1)], a.Ids[(null, 1)], a.Ids[(null, 2)]], Ids(entries));
        Assert.Equal([0, 1, -1, -1], entries.Select(e => e.SeasonKey!.Value).ToArray());
        Assert.Equal(-1, TimelineEngine.SeasonKeys([new SeasonInfo(Guid.NewGuid(), null), new SeasonInfo(Guid.NewGuid(), 3)]).Values.First());
        Assert.True(TimelineEngine.SeasonOrder(9999) < TimelineEngine.SeasonOrder(-1) && TimelineEngine.SeasonOrder(-1) < TimelineEngine.SeasonOrder(-2));
    }

    [Fact]
    public void AnItemInSeveralPlacesAppearsOnce()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 3)), Weekly);
        var view = View(Node(a.Source), Single(lib.Source(a.Ids[(1, 2)])));

        Assert.Equal(3, Engine.Build(view, TimelineOrder.Manual, lib).Count);
    }

    [Fact]
    public void SourcesTheUserCannotSeeAreLeftOut()
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 2)), Weekly);
        var b = lib.Series(Seasons((1, 2)), Weekly);
        lib.Hide(b.Source);

        Assert.Equal([a.Ids[(1, 1)], a.Ids[(1, 2)]], Ids(Engine.Build(View(Node(a.Source), Node(b.Source)), TimelineOrder.Chronological, lib)));
    }

    [Theory]
    [InlineData(TimelineOrder.Manual)]
    [InlineData(TimelineOrder.Chronological)]
    public void TheOrderDoesNotDependOnTheOrderTheLibraryReturnsEpisodesIn(TimelineOrder order)
    {
        var lib = new Lib();
        var a = lib.Series(Seasons((1, 30), (2, 30)), (s, e) => D(2010, 1 + (e % 3), 1 + (e % 5)));
        var b = lib.Series(Seasons((1, 30)), (s, e) => D(2010, 1 + (e % 3), 1 + (e % 5)));
        var movie = lib.Item(D(2010, 2, 3));
        var view = View(Node(a.Source), Node(b.Source), Single(lib.Source(movie), new EpisodeAnchor(a.Source, 1, 10, AnchorPlacement.Before)));

        var baseline = Ids(Engine.Build(view, order, lib));
        for (var seed = 1; seed <= 5; seed++)
        {
            lib.Shuffle(seed);
            Assert.Equal(baseline, Ids(Engine.Build(view, order, lib)));
        }

        Assert.Equal(baseline.Length, baseline.Distinct().Count());
    }

    /// <summary>Pagination boundaries: every page size reproduces the whole timeline, once each.</summary>
    [Theory]
    [InlineData(TimelineOrder.Manual)]
    [InlineData(TimelineOrder.Chronological)]
    public async Task PagesNeverMissOrRepeatAnEntryAcrossAThousandsEntryTimeline(TimelineOrder order)
    {
        using var w = new World();
        var user = Guid.NewGuid();
        var random = new Random(7);
        var series = new List<MediaItem>();
        for (var s = 0; s < 3; s++)
        {
            var item = w.Series($"S{s}", $"{s}");
            w.Users.Visible.Add(item.Id);
            var seasonId = Guid.NewGuid();
            w.Users.SeasonsOf[item.Id] = [new MediaBrowser.Model.Dto.BaseItemDto { Id = seasonId, IndexNumber = 1, Name = "Season 1" }];
            // Many identical dates, some missing.
            w.Users.Indexes[item.Id] = Enumerable.Range(1, 1200).Select(e => new EpisodeKey(Guid.NewGuid(), seasonId, 1, e, random.Next(4) == 0 ? null : D(2000 + (e / 40)))).ToList();
            w.Users.Visible.UnionWith(w.Users.Indexes[item.Id].Select(e => e.Id));
            series.Add(item);
        }

        var movie = w.Library.Add("M", MediaKind.Movie, ids: ("Tmdb", "m"));
        w.Users.Visible.Add(movie.Id);
        w.Users.Dates[movie.Id] = D(2010);
        var f = await w.Create("Big", series.ToArray());
        f = await w.Store.UpdateAsync(f.Document.Id, f.ETag, d => w.Views.AddNode(d, d.Views[0].Id, new AddNodeRequest("item", movie.Id, null, null, null, null, null, null, series[0].Id, 1, 600, AnchorPlacement.After), _ => true));
        var view = f.Document.Views[0].Id;
        var full = (await w.Browser.TimelineAsync(user, f.Document.Id, view, order, 0, 200)).TotalRecordCount;
        Assert.Equal(3601, full);

        var reference = new List<Guid>();
        for (var start = 0; start < full; start += 200)
        {
            reference.AddRange((await w.Browser.TimelineAsync(user, f.Document.Id, view, order, start, 200)).Items.Select(e => e.Item!.Id));
        }

        Assert.Equal(full, reference.Count);
        Assert.Equal(full, reference.Distinct().Count());
        // Small pages are checked over the first 300 entries (each request rebuilds the order), larger ones over everything.
        foreach (var size in new[] { 1, 7, 50, 199, 200 })
        {
            var stop = size <= 7 ? 300 : full;
            var pages = new List<Guid>();
            for (var start = 0; start < stop; start += size)
            {
                var page = await w.Browser.TimelineAsync(user, f.Document.Id, view, order, start, size);
                Assert.All(page.Items.Select((e, i) => (e, i)), x => Assert.Equal(start + x.i, x.e.Index));
                pages.AddRange(page.Items.Select(e => e.Item!.Id));
            }

            Assert.Equal(reference.Take(pages.Count), pages);
            Assert.True(pages.Count >= stop);
        }

        // The boundaries around the anchored movie: the page ends before it, then starts at it.
        var at = reference.IndexOf(movie.Id);
        Assert.True(at > 0);
        Assert.Equal(movie.Id, (await w.Browser.TimelineAsync(user, f.Document.Id, view, order, at, 1)).Items.Single().Item!.Id);
        Assert.Equal(reference[at - 1], (await w.Browser.TimelineAsync(user, f.Document.Id, view, order, at - 1, 1)).Items.Single().Item!.Id);
        Assert.Empty((await w.Browser.TimelineAsync(user, f.Document.Id, view, order, full, 10)).Items);
    }

    [Fact]
    public async Task NextIsTheFirstUnplayedEntryInTheChosenOrder()
    {
        using var w = new World();
        var user = Guid.NewGuid();
        var item = w.Series("S", "1");
        w.Users.Visible.Add(item.Id);
        var seasonId = Guid.NewGuid();
        w.Users.SeasonsOf[item.Id] = [new MediaBrowser.Model.Dto.BaseItemDto { Id = seasonId, IndexNumber = 1 }];
        var episodes = Enumerable.Range(1, 5).Select(e => new EpisodeKey(Guid.NewGuid(), seasonId, 1, e, D(2000 + e))).ToList();
        w.Users.Indexes[item.Id] = episodes;
        w.Users.Visible.UnionWith(episodes.Select(e => e.Id));
        var f = await w.Create("F", item);
        var view = f.Document.Views[0].Id;

        Assert.Equal(episodes[0].Id, (await w.Browser.NextAsync(user, f.Document.Id, view, TimelineOrder.Manual))!.Item!.Id);
        w.Users.Played.UnionWith(episodes.Take(3).Select(e => e.Id));
        var next = (await w.Browser.NextAsync(user, f.Document.Id, view, null))!;
        Assert.Equal((episodes[3].Id, 3), (next.Item!.Id, next.Index));
        w.Users.Played.UnionWith(episodes.Select(e => e.Id));
        Assert.Null(await w.Browser.NextAsync(user, f.Document.Id, view, TimelineOrder.Chronological));
    }

    [Fact]
    public async Task SeasonsBeyondTwoHundredAreNeitherTruncatedNorSkipped()
    {
        using var w = new World();
        var user = Guid.NewGuid();
        var item = w.Series("Long", "1");
        w.Users.AddSeasons(item.Id, Enumerable.Range(1, 450).ToArray());
        w.Users.SeasonsOf[item.Id].Add(new MediaBrowser.Model.Dto.BaseItemDto { Id = Guid.NewGuid(), Name = "Season Unknown", IndexNumber = null });
        var f = await w.Create("Long", item);
        var view = f.Document.Views[0].Id;

        var flat = (await w.Browser.SectionsAsync(user, f.Document.Id, view, true, 0, 200)).TotalRecordCount;

        Assert.Equal(451, flat);
        var last = (await w.Browser.SectionsAsync(user, f.Document.Id, view, true, 450, 10)).Items.Single();
        Assert.Equal(-1, last.SeasonNumber);
        Assert.Equal("Season Unknown", last.Name);
        var episodes = await w.Browser.ItemsAsync(user, f.Document.Id, view, f.Document.Views[0].Nodes[0].Id, -1, 0, 10);
        Assert.Equal(0, episodes.TotalRecordCount);
    }
}
