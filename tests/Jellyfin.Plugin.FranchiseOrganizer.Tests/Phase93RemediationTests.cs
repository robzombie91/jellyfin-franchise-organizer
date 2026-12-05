using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Model.Dto;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.3 review remediation: section listings, counts and the Next entry must agree with the timeline (hidden entries, anchors, permissions, repeated season numbers).</summary>
public sealed class Phase93RemediationTests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    // A series whose seasons hold the given number of episodes; every episode is visible and named "<name> <season>x<episode>".
    private MediaItem MakeSeries(string name, string tvdb, params (int Season, int Count)[] seasons)
    {
        var item = _w.Series(name, tvdb);
        _w.Users.Visible.Add(item.Id);
        var infos = new List<BaseItemDto>();
        var index = new List<EpisodeKey>();
        foreach (var (number, count) in seasons)
        {
            var seasonId = Guid.NewGuid();
            infos.Add(new BaseItemDto { Id = seasonId, Name = $"Season {number}", IndexNumber = number });
            var episodes = Enumerable.Range(1, count).Select(e => new BaseItemDto { Id = Guid.NewGuid(), Name = $"{name} {number}x{e}", IndexNumber = e }).ToList();
            _w.Users.EpisodesOf[seasonId] = episodes;
            index.AddRange(episodes.Select(e => new EpisodeKey(e.Id, seasonId, number, e.IndexNumber, new DateTime(2000 + number, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(e.IndexNumber!.Value))));
            foreach (var e in episodes) { _w.Users.Names[e.Id] = e.Name!; }
        }

        _w.Users.SeasonsOf[item.Id] = infos;
        _w.Users.Indexes[item.Id] = index;
        _w.Users.Visible.UnionWith(index.Select(e => e.Id));
        return item;
    }

    private MediaItem MakeMovie(string name)
    {
        var movie = _w.Library.Add(name, MediaKind.Movie, ids: ("Tmdb", name));
        _w.Users.Visible.Add(movie.Id);
        _w.Users.Names[movie.Id] = name;
        _w.Users.Dates[movie.Id] = new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return movie;
    }

    private Guid[] EpisodeIds(MediaItem series, int season) => _w.Users.Indexes[series.Id].Where(e => e.Season == season).OrderBy(e => e.Episode).Select(e => e.Id).ToArray();

    private async Task<StoredFranchise> Edit(StoredFranchise f, Func<FranchiseDocument, FranchiseDocument> change) => await _w.Store.UpdateAsync(f.Document.Id, f.ETag, change);

    private static AddNodeRequest Anchored(Guid item, Guid series, int season, int episode) => new("item", item, null, null, null, null, null, null, series, season, episode, AnchorPlacement.After);

    private async Task<IReadOnlyList<Guid>> AllItems(StoredFranchise f, Guid node, int season, int page, Guid? user = null)
    {
        var ids = new List<Guid>();
        var view = f.Document.Views[0].Id;
        for (var start = 0; ; start += page)
        {
            var result = await _w.Browser.ItemsAsync(user ?? User, f.Document.Id, view, node, season, start, page);
            ids.AddRange(result.Items.Select(i => i.Id));
            if (result.Items.Count == 0 || ids.Count >= result.TotalRecordCount) { return ids; }
        }
    }

    [Fact]
    public async Task EpisodeHiddenOneByOneIsLeftOutOfAnchoredAndUnanchoredSeasonsAndTheTimeline()
    {
        var show = MakeSeries("Show", "1", (1, 5), (2, 5));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(movie.Id, show.Id, 1, 2), _ => true));
        var node = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(node, 1, 4, null, true)));   // season 1 has an anchored film
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(node, 2, 2, null, true)));   // season 2 has none: it used to go straight to Jellyfin's list
        var s1 = EpisodeIds(show, 1);
        var s2 = EpisodeIds(show, 2);

        var first = await _w.Browser.ItemsAsync(User, f.Document.Id, view, node, 1, 0, 50);
        Assert.Equal([s1[0], s1[1], movie.Id, s1[2], s1[4]], first.Items.Select(i => i.Id).ToArray());
        Assert.Equal(5, first.TotalRecordCount);
        var second = await _w.Browser.ItemsAsync(User, f.Document.Id, view, node, 2, 0, 50);
        Assert.Equal([s2[0], s2[2], s2[3], s2[4]], second.Items.Select(i => i.Id).ToArray());
        Assert.Equal(4, second.TotalRecordCount);

        // The same two lists, page by page, are what the timeline holds: no listing offers an episode the Play queue skips.
        var timeline = (await _w.Browser.TimelineAsync(User, f.Document.Id, view, TimelineOrder.Manual, 0, 200)).Items.Select(e => e.Item!.Id).ToArray();
        Assert.Equal(first.Items.Select(i => i.Id).Concat(second.Items.Select(i => i.Id)).ToArray(), timeline);
        Assert.DoesNotContain(s1[3], timeline);
        Assert.DoesNotContain(s2[1], timeline);
        Assert.Equal(timeline, (await AllItems(f, node, 1, 2)).Concat(await AllItems(f, node, 2, 3)).ToArray());
    }

    [Fact]
    public async Task SeasonSectionsReportTheirOwnEntryCountsEvenWhenSeasonNumbersRepeatAcrossSeries()
    {
        var alpha = MakeSeries("Alpha", "1", (1, 4), (2, 3));
        var beta = MakeSeries("Beta", "2", (1, 6));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", alpha, beta);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(movie.Id, alpha.Id, 1, 1), _ => true));
        var alphaNode = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(f.Document.Views[0].Nodes[1].Id, 1, 6, null, true)));

        var sections = (await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items.Where(s => s.Kind == SectionKind.Season).ToList();

        Assert.Equal([5, 3, 5], sections.Select(s => s.ItemCount).ToArray()); // Alpha 1 (4 + the anchored film), Alpha 2, Beta 1 (one of six hidden)
        Assert.Equal([4, 3, 5], sections.Select(s => s.EpisodeCount).ToArray()); // the film is an entry of its season, not an episode
        Assert.Equal(alphaNode, sections[0].NodeId);
        Assert.Equal(1, sections[0].SeasonNumber);
        Assert.Equal(1, sections[2].SeasonNumber);
        Assert.NotEqual(sections[0].NodeId, sections[2].NodeId);
        // The count of a section is what its listing returns.
        foreach (var s in sections) { Assert.Equal(s.ItemCount, (await _w.Browser.ItemsAsync(User, f.Document.Id, view, s.NodeId, s.SeasonNumber, 0, 50)).TotalRecordCount); }
    }

    [Fact]
    public async Task AnchoredSectionPagesNeitherRepeatNorSkipWhenTheUserCannotSeeSomeEntries()
    {
        var show = MakeSeries("Show", "1", (1, 9));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(movie.Id, show.Id, 1, 3), _ => true));
        var node = f.Document.Views[0].Nodes[0].Id;
        var episodes = EpisodeIds(show, 1);
        // Episodes 2 and 3 and 6 are stale in the index but not visible to this user (a permission change the index has not caught up with).
        _w.Users.Visible.ExceptWith([episodes[1], episodes[2], episodes[5]]);
        var expected = new[] { episodes[0], movie.Id, episodes[3], episodes[4], episodes[6], episodes[7], episodes[8] };

        var total = (await _w.Browser.ItemsAsync(User, f.Document.Id, view, node, 1, 0, 3)).TotalRecordCount;
        Assert.Equal(expected.Length, total);
        foreach (var page in new[] { 1, 2, 3, 4, 7, 50 })
        {
            var all = await AllItems(f, node, 1, page);
            Assert.Equal(expected, all.ToArray());
            Assert.Equal(all.Count, all.Distinct().Count());
        }

        // Every page but the last is full: the page boundary is counted in entries the user can see.
        var firstPage = await _w.Browser.ItemsAsync(User, f.Document.Id, view, node, 1, 0, 4);
        Assert.Equal(4, firstPage.Items.Count);
    }

    [Fact]
    public async Task NextNamesTheSectionThatListsItAndWhereInIt()
    {
        var alpha = MakeSeries("Alpha", "1", (1, 3), (2, 4));
        var beta = MakeSeries("Beta", "2", (1, 3), (2, 4));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", alpha, beta);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(movie.Id, alpha.Id, 1, 2), _ => true));
        var alphaNode = f.Document.Views[0].Nodes[0].Id;
        var betaNode = f.Document.Views[0].Nodes[1].Id;
        var a1 = EpisodeIds(alpha, 1);
        var a2 = EpisodeIds(alpha, 2);
        var b1 = EpisodeIds(beta, 1);

        // An anchored film is next: it is listed in Alpha's season 1, between episodes 2 and 3.
        _w.Users.Played.UnionWith(a1.Take(2));
        var film = (await _w.Browser.NextAsync(User, f.Document.Id, view, TimelineOrder.Manual))!;
        Assert.Equal(movie.Id, film.Item!.Id);
        Assert.Equal(alphaNode, film.SectionNodeId);
        Assert.Equal(1, film.SeasonNumber);
        Assert.Equal(2, film.SectionIndex);
        Assert.NotEqual(film.NodeId, film.SectionNodeId);
        Assert.Equal(film.Item.Id, (await _w.Browser.ItemsAsync(User, f.Document.Id, view, film.SectionNodeId!.Value, film.SeasonNumber, film.SectionIndex!.Value, 1)).Items.Single().Id);

        // An episode in a season whose number Alpha shares with Beta: the section node tells them apart.
        _w.Users.Played.UnionWith([movie.Id, a1[2], .. a2, b1[0]]);
        var next = (await _w.Browser.NextAsync(User, f.Document.Id, view, TimelineOrder.Manual))!;
        Assert.Equal(b1[1], next.Item!.Id);
        Assert.Equal(betaNode, next.SectionNodeId);
        Assert.Equal(1, next.SeasonNumber);
        Assert.Equal(1, next.SectionIndex);
        Assert.Equal(b1[1], (await _w.Browser.ItemsAsync(User, f.Document.Id, view, next.SectionNodeId!.Value, next.SeasonNumber, next.SectionIndex!.Value, 1)).Items.Single().Id);

        // The index is a manual-order position only; a chronological Next does not claim one.
        Assert.Null((await _w.Browser.NextAsync(User, f.Document.Id, view, TimelineOrder.Chronological))!.SectionIndex);
    }

    [Fact]
    public async Task NextPointsDeepIntoALongSeasonWithoutAnyFetchingByTheClient()
    {
        var show = MakeSeries("Long", "1", (1, 400));
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var node = f.Document.Views[0].Nodes[0].Id;
        var episodes = EpisodeIds(show, 1);
        _w.Users.Played.UnionWith(episodes.Take(317));

        var next = (await _w.Browser.NextAsync(User, f.Document.Id, view, TimelineOrder.Manual))!;

        Assert.Equal(317, next.SectionIndex);
        Assert.Equal(episodes[317], (await _w.Browser.ItemsAsync(User, f.Document.Id, view, node, 1, 317, 1)).Items.Single().Id);
    }

    [Fact]
    public async Task AStandaloneEntryIsItsOwnSectionAndNeedsNoIndex()
    {
        var movie = MakeMovie("Film");
        var show = MakeSeries("Show", "1", (1, 2));
        var f = await _w.Create("F", show, movie);
        var view = f.Document.Views[0].Id;
        _w.Users.Played.UnionWith(EpisodeIds(show, 1));

        var next = (await _w.Browser.NextAsync(User, f.Document.Id, view, TimelineOrder.Manual))!;

        Assert.Equal(movie.Id, next.Item!.Id);
        Assert.Equal(next.NodeId, next.SectionNodeId);
        Assert.Null(next.SectionIndex);
    }
}
