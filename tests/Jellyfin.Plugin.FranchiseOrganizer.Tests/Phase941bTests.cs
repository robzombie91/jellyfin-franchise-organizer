using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Model.Dto;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.4.1B: the timeline outline (search and jump) and the cached visible timeline (pages, flat counts, outline).</summary>
public sealed class Phase941bTests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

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

    private async Task<StoredFranchise> Edit(StoredFranchise f, Func<FranchiseDocument, FranchiseDocument> change) => await _w.Store.UpdateAsync(f.Document.Id, f.ETag, change);

    private static AddNodeRequest Anchored(Guid item, Guid series, int season, int episode) => new("item", item, null, null, null, null, null, null, series, season, episode, AnchorPlacement.After);

    private async Task<(StoredFranchise F, MediaItem Alpha, MediaItem Beta, MediaItem Movie)> Fixture()
    {
        var alpha = MakeSeries("Alpha", "1", (1, 4), (2, 3));
        var beta = MakeSeries("Beta", "2", (1, 6));   // season 1 again: equal numbers in another series
        var movie = MakeMovie("The Film");
        var f = await _w.Create("F", alpha, beta);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(movie.Id, alpha.Id, 1, 2), _ => true));
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(f.Document.Views[0].Nodes[1].Id, 1, 6, null, true)));   // Beta 1x6 hidden
        return (f, alpha, beta, movie);
    }

    [Fact]
    public async Task TheOutlineMatchesTheTimelineEntryForEntryInBothOrders()
    {
        var (f, _, _, _) = await Fixture();
        var view = f.Document.Views[0].Id;
        foreach (var order in new[] { TimelineOrder.Manual, TimelineOrder.Chronological })
        {
            var page = await _w.Browser.TimelineAsync(User, f.Document.Id, view, order, 0, 200);
            var outline = await _w.Browser.OutlineAsync(User, f.Document.Id, view, order);
            Assert.Equal(page.TotalRecordCount, outline.Total);
            Assert.Equal(page.Revision, outline.Revision);
            Assert.Equal(page.Items.Select(e => (e.Index, e.Item!.Id)).ToArray(), outline.Entries.Select(e => (e.Index, e.ItemId)).ToArray());
        }
    }

    [Fact]
    public async Task TheOutlineNamesEntriesTellsEqualSeasonNumbersApartAndRespectsHiddenEntriesAndAnchors()
    {
        var (f, alpha, beta, movie) = await Fixture();
        var view = f.Document.Views[0].Id;
        var outline = (await _w.Browser.OutlineAsync(User, f.Document.Id, view, TimelineOrder.Manual)).Entries;
        Assert.Equal(4 + 3 + 5 + 1, outline.Count);                                     // Beta 1x6 is hidden; the film is one entry
        Assert.DoesNotContain(outline, e => e.Name == "Beta 1x6");
        var film = Assert.Single(outline, e => e.ItemId == movie.Id);
        Assert.Equal("Movie", film.Kind);
        Assert.Equal(2, film.Index);                                                     // anchored after Alpha 1x2
        Assert.Equal("Alpha 1x2", outline[1].Name);
        var alphaS1 = outline.Where(e => e.Kind == "Episode" && e.Season == 1 && e.Name.StartsWith("Alpha", StringComparison.Ordinal)).Select(e => e.SectionNodeId).Distinct().ToList();
        var betaS1 = outline.Where(e => e.Kind == "Episode" && e.Season == 1 && e.Name.StartsWith("Beta", StringComparison.Ordinal)).Select(e => e.SectionNodeId).Distinct().ToList();
        Assert.Single(alphaS1);
        Assert.Single(betaS1);
        Assert.NotEqual(alphaS1[0], betaS1[0]);                                          // S1 of Alpha and S1 of Beta are different places
        Assert.All(outline.Where(e => e.Kind == "Episode"), e => Assert.False(string.IsNullOrEmpty(e.Section)));
        _ = (alpha, beta);
    }

    [Fact]
    public async Task TheOutlineOnlyHoldsWhatTheUserCanSee()
    {
        var (f, alpha, _, movie) = await Fixture();
        var view = f.Document.Views[0].Id;
        _w.Users.Visible.Remove(movie.Id);                                               // e.g. the film is in a library this user cannot open
        var outline = await _w.Browser.OutlineAsync(User, f.Document.Id, view, TimelineOrder.Manual);
        Assert.DoesNotContain(outline.Entries, e => e.ItemId == movie.Id);
        Assert.Equal(Enumerable.Range(0, outline.Total).ToArray(), outline.Entries.Select(e => e.Index).ToArray());   // indexes are the user's own, without gaps
        _ = alpha;
    }

    [Fact]
    public async Task TheCachedTimelineFollowsDocumentEditsVisibilityChangesAndUsers()
    {
        var (f, alpha, _, movie) = await Fixture();
        var view = f.Document.Views[0].Id;
        int Count(Guid user) => _w.Browser.TimelineAsync(user, f.Document.Id, view, TimelineOrder.Manual, 0, 200).Result.TotalRecordCount;
        Assert.Equal(13, Count(User));
        Assert.Equal(13, Count(User));                                                   // served again (cached)
        Assert.True(_w.Browser.CachedTimelines >= 1);

        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(f.Document.Views[0].Nodes[0].Id, 2, 3, null, true)));
        Assert.Equal(12, Count(User));                                                   // a saved edit (new revision) is seen at once

        _w.Users.Visible.Remove(movie.Id);
        Assert.Equal(11, Count(User));                                                   // a visibility change (index revision) is seen at once
        var sections = (await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items.Where(s => s.Kind == SectionKind.Season).ToList();
        Assert.Equal([4, 2, 5], sections.Select(s => s.ItemCount).ToArray());           // flat counts come from the same, current list
        Assert.Equal([4, 2, 5], sections.Select(s => s.EpisodeCount).ToArray());

        var other = Guid.NewGuid();
        Assert.Equal(11, Count(other));                                                  // each user has an entry of their own
        _ = alpha;
    }

    [Fact]
    public async Task RevokingAccessWhileATimelineIsCachedTakesEffectAtOnceEverywhere()
    {
        var (f, _, beta, movie) = await Fixture();
        var view = f.Document.Views[0].Id;
        var other = Guid.NewGuid();
        // Both users have the whole franchise cached (pages, outline, flat counts, Next Up).
        foreach (var u in new[] { User, other })
        {
            Assert.Equal(13, (await _w.Browser.TimelineAsync(u, f.Document.Id, view, TimelineOrder.Manual, 0, 200)).TotalRecordCount);
            Assert.Equal(13, (await _w.Browser.OutlineAsync(u, f.Document.Id, view, TimelineOrder.Manual)).Total);
        }

        // Access to Beta and the film is revoked (in the fake, the visible set; in Jellyfin, the access fingerprint in IndexRevision), with no event and no expiry.
        var betaItems = _w.Users.Indexes[beta.Id].Select(e => e.Id).Append(beta.Id).Append(movie.Id).ToHashSet();
        _w.Users.Visible.ExceptWith(betaItems);
        var page = await _w.Browser.TimelineAsync(User, f.Document.Id, view, TimelineOrder.Manual, 0, 200);
        var outline = await _w.Browser.OutlineAsync(User, f.Document.Id, view, TimelineOrder.Manual);
        Assert.Equal(7, page.TotalRecordCount);                                                           // Alpha's 4 + 3 only
        Assert.DoesNotContain(page.Items, e => betaItems.Contains(e.Item!.Id));
        Assert.DoesNotContain(outline.Entries, e => betaItems.Contains(e.ItemId));                         // no ids, names or counts of revoked items
        Assert.DoesNotContain(outline.Entries, e => e.Name.StartsWith("Beta", StringComparison.Ordinal) || e.Name == "The Film");
        Assert.Equal(7, outline.Total);
        var counts = (await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items.Where(s => s.Kind == SectionKind.Season).Sum(s => s.EpisodeCount ?? 0);
        Assert.Equal(7, counts);
        var next = await _w.Browser.NextAsync(User, f.Document.Id, view, TimelineOrder.Manual);
        Assert.True(next is null || !betaItems.Contains(next.Item!.Id));
    }

    [Fact]
    public async Task ViewingOrderEditsReachTheCachedTimelineAtOnce()
    {
        var (f, alpha, beta, _) = await Fixture();
        var view = f.Document.Views[0].Id;
        var before = (await _w.Browser.OutlineAsync(User, f.Document.Id, view, TimelineOrder.Manual)).Entries.Select(e => e.ItemId).ToList();
        var betaNode = f.Document.Views[0].Nodes[1].Id;                                                     // Beta (as in Fixture)
        f = await Edit(f, d => _w.Views.MoveNode(d, view, betaNode, new MoveNodeRequest(null, 0)));        // Beta first
        var page = await _w.Browser.TimelineAsync(User, f.Document.Id, view, TimelineOrder.Manual, 0, 200);
        var after = (await _w.Browser.OutlineAsync(User, f.Document.Id, view, TimelineOrder.Manual)).Entries.Select(e => e.ItemId).ToList();
        Assert.NotEqual(before, after);
        Assert.Equal(after, page.Items.Select(e => e.Item!.Id).ToList());                                  // pages and outline agree on the new order
        Assert.Equal("Beta 1x1", _w.Users.Names[after[0]]);
        Assert.Equal(before.OrderBy(x => x).ToList(), after.OrderBy(x => x).ToList());                    // same entries, nothing lost or repeated
        f = await Edit(f, d => _w.Views.UpdateView(d, view, new UpdateViewRequest(null, null, ViewOrdering.Chronological)));
        Assert.Equal(f.Document.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), (await _w.Browser.OutlineAsync(User, f.Document.Id, view, null)).Revision.Split('.')[0][1..]);
        _ = alpha;
    }

    [Fact]
    public async Task TheCacheStaysBounded()
    {
        var (f, _, _, _) = await Fixture();
        var view = f.Document.Views[0].Id;
        for (var i = 0; i < 80; i++) { await _w.Browser.TimelineAsync(Guid.NewGuid(), f.Document.Id, view, TimelineOrder.Manual, 0, 10); }
        Assert.InRange(_w.Browser.CachedTimelines, 1, 32);
    }
}
