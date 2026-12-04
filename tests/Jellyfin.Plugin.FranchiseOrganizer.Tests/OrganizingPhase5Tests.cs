using System.Text.Json.Nodes;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Model.Dto;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 5: editing orderings, anchors and entry overrides, and the schema 3 migration.</summary>
public sealed class OrganizingPhase5Tests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();
    private readonly MediaItem _kai;
    private readonly MediaItem _movie;

    public OrganizingPhase5Tests()
    {
        _kai = _w.Series("Kai", "1");
        _movie = _w.Library.Add("Movie", MediaKind.Movie, ids: ("Tmdb", "m"));
        _w.Users.AddSeasons(_kai.Id, 1, 2);
        _w.Users.Visible.Add(_movie.Id);
        _w.Users.Names[_movie.Id] = "Movie";
        _w.Users.Dates[_movie.Id] = new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        // Index for the timeline, matching the seasons above.
        _w.Users.Indexes[_kai.Id] = _w.Users.SeasonsOf[_kai.Id].SelectMany(s => _w.Users.EpisodesOf[s.Id].Select(e => new EpisodeKey(e.Id, s.Id, s.IndexNumber, e.IndexNumber, new DateTime(2000 + s.IndexNumber!.Value, e.IndexNumber!.Value, 1, 0, 0, 0, DateTimeKind.Utc)))).ToList();
        _w.Users.Visible.UnionWith(_w.Users.Indexes[_kai.Id].Select(e => e.Id));
    }

    public void Dispose() => _w.Dispose();

    private async Task<StoredFranchise> Edit(StoredFranchise f, Func<FranchiseDocument, FranchiseDocument> change) => await _w.Store.UpdateAsync(f.Document.Id, f.ETag, change);

    private static AddNodeRequest Anchored(Guid item, Guid series, int season, int episode, AnchorPlacement placement = AnchorPlacement.After)
        => new("item", item, null, null, null, null, null, null, series, season, episode, placement);

    [Fact]
    public async Task AnchorsAreAddedMovedClearedAndPrunedWithTheirSeries()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(_movie.Id, _kai.Id, 1, 2), _ => true));
        var node = (ItemNode)f.Document.Views[0].Nodes[^1];
        Assert.Equal((1, 2, AnchorPlacement.After), (node.Anchor!.Season, node.Anchor.Episode, node.Anchor.Placement));
        Assert.Equal(2, f.Document.Sources.Count);

        f = await Edit(f, d => _w.Views.SetAnchor(d, view, node.Id, new SetAnchorRequest(_kai.Id, 2, 1, AnchorPlacement.Before), _ => true));
        Assert.Equal((2, 1, AnchorPlacement.Before), (((ItemNode)f.Document.Views[0].Nodes[^1]).Anchor!.Season, ((ItemNode)f.Document.Views[0].Nodes[^1]).Anchor!.Episode, ((ItemNode)f.Document.Views[0].Nodes[^1]).Anchor!.Placement));
        f = await Edit(f, d => _w.Views.ClearAnchor(d, view, node.Id));
        Assert.Null(((ItemNode)f.Document.Views[0].Nodes[^1]).Anchor);

        // Removing the series (and so its anchors) leaves the movie where it was added, unanchored.
        f = await Edit(f, d => _w.Views.SetAnchor(d, view, node.Id, new SetAnchorRequest(_kai.Id, 1, 1), _ => true));
        f = await Edit(f, d => _w.Editor.Apply(d, d.Name, d.Sources.Where(s => s.Ref.Kind != MediaKind.Series).Select(s => (SourceInput?)new SourceInput(s.Id, null)).ToList(), _ => true));
        Assert.Null(((ItemNode)Assert.Single(f.Document.Views[0].Nodes)).Anchor);
    }

    [Fact]
    public async Task AnchorOnlyServesItemEntriesAndSeriesSources()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        var d = f.Document;
        FranchiseError Refusal(Func<FranchiseDocument> edit) => Assert.Throws<FranchiseException>(edit).Error;

        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Anchored(_movie.Id, _movie.Id, 1, 1), _ => true))); // not a series
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null, _kai.Id), _ => true))); // no season or episode
        Assert.Equal(FranchiseError.NotFound, Refusal(() => _w.Views.SetAnchor(d, view, d.Views[0].Nodes[0].Id, new SetAnchorRequest(_kai.Id, 1, 1), _ => true))); // a series node, not an item
        var withItem = _w.Views.AddNode(d, view, Anchored(_movie.Id, _kai.Id, 1, 1), _ => true);
        var bad = withItem with { Views = [withItem.Views[0] with { Nodes = [.. withItem.Views[0].Nodes.Take(1), ((ItemNode)withItem.Views[0].Nodes[1]) with { Anchor = new EpisodeAnchor(withItem.Sources[1].Id, 1, 1, AnchorPlacement.After) }] }] };
        await Assert.ThrowsAsync<FranchiseException>(() => _w.Store.UpdateAsync(f.Document.Id, f.ETag, _ => bad));
    }

    [Fact]
    public async Task EntryOverridesAreSetClearedPrunedAndValidated()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        var series = f.Document.Views[0].Nodes[0].Id;
        var date = new DateTime(2020, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(series, 1, 2, date, null)));
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(series, 1, 3, null, true)));
        Assert.Equal(2, f.Document.Views[0].EntryOverrides.Count);
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(series, 1, 3, null, false)));
        Assert.Single(f.Document.Views[0].EntryOverrides);

        // Wrong shapes and ranges are refused when written.
        foreach (var bad in new[] { new SetEntryOverrideRequest(series, null, null, date, null), new SetEntryOverrideRequest(series, 1, 1, new DateTime(1800, 1, 1, 0, 0, 0, DateTimeKind.Utc), null), new SetEntryOverrideRequest(Guid.NewGuid(), 1, 1, date, null) })
        {
            var edited = _w.Views.SetEntryOverride(f.Document, view, bad);
            await Assert.ThrowsAsync<FranchiseException>(() => _w.Store.UpdateAsync(f.Document.Id, f.ETag, _ => edited));
        }

        f = await Edit(f, d => _w.Views.RemoveNode(d, view, series));
        Assert.Empty(f.Document.Views[0].EntryOverrides);
    }

    [Fact]
    public async Task OrderingIsPerViewAndCopiedWithTheView()
    {
        var f = await _w.Create("F", _kai);
        var first = f.Document.Views[0];
        f = await Edit(f, d => _w.Views.SetEntryOverride(d, first.Id, new SetEntryOverrideRequest(first.Nodes[0].Id, 1, 1, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc), null)));
        f = await Edit(f, d => _w.Views.CreateView(d, new CreateViewRequest("Chronology", null, first.Id, ViewOrdering.Chronological)));
        var copy = f.Document.Views[1];

        Assert.Equal((ViewOrdering.Manual, ViewOrdering.Chronological), (f.Document.Views[0].Ordering, copy.Ordering));
        Assert.Equal(copy.Nodes[0].Id, Assert.Single(copy.EntryOverrides).Key.NodeId);
        f = await Edit(f, d => _w.Views.UpdateView(d, first.Id, new UpdateViewRequest(null, null, ViewOrdering.Chronological)));
        Assert.Equal(ViewOrdering.Chronological, f.Document.Views[0].Ordering);

        // The two views order the same entries independently.
        var manual = await _w.Browser.TimelineAsync(User, f.Document.Id, first.Id, TimelineOrder.Manual, 0, 50);
        var chrono = await _w.Browser.TimelineAsync(User, f.Document.Id, copy.Id, null, 0, 50);
        Assert.Equal(6, manual.TotalRecordCount);
        Assert.Equal(manual.Items.Select(e => e.Item!.Id).Order(), chrono.Items.Select(e => e.Item!.Id).Order());
        Assert.NotEqual(manual.Items.Select(e => e.Item!.Id), chrono.Items.Select(e => e.Item!.Id)); // the corrected date moved S1E1 to 2021
        Assert.Equal(DateSource.Override, chrono.Items[^1].DateSource);
    }

    [Fact]
    public async Task AnchoredItemsAppearInTheirSeasonsListingAndNotAsSeparateSections()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, Anchored(_movie.Id, _kai.Id, 1, 2), _ => true));
        var series = f.Document.Views[0].Nodes[0].Id;

        var sections = (await _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 50)).Items;
        Assert.Equal(2, sections.Count);
        Assert.All(sections, s => Assert.Equal(SectionKind.Season, s.Kind));

        var season1 = await _w.Browser.ItemsAsync(User, f.Document.Id, view, series, 1, 0, 10);
        var episodes = _w.Users.EpisodesOf[_w.Users.SeasonsOf[_kai.Id][0].Id].Select(e => e.Id).ToArray();
        Assert.Equal([episodes[0], episodes[1], _movie.Id, episodes[2]], season1.Items.Select(i => i.Id).ToArray());
        Assert.Equal(4, season1.TotalRecordCount);
        var season2 = await _w.Browser.ItemsAsync(User, f.Document.Id, view, series, 2, 0, 10);
        Assert.Equal(3, season2.TotalRecordCount); // untouched seasons keep the direct Jellyfin listing
    }

    /// <summary>Schema 2 files (no ordering, anchors or entry overrides) keep loading; only content that needs schema 3 raises the version.</summary>
    [Fact]
    public async Task VersionTwoFilesLoadAndOnlyAFeatureThatNeedsThreeMigratesThem()
    {
        var f = await _w.Create("F", _kai);
        f = await Edit(f, d => _w.Views.AddNode(d, d.Views[0].Id, new AddNodeRequest("season", _kai.Id, 1, null, null, null, null, null), _ => true));
        var file = _w.MainFile(f.Document.Id);
        Assert.Equal(2, f.Document.SchemaVersion);
        var json = JsonNode.Parse(File.ReadAllText(file))!;
        foreach (var view in json["views"]!.AsArray())
        {
            view!.AsObject().Remove("ordering");
            view.AsObject().Remove("entryOverrides");
        }

        File.WriteAllText(file, json.ToJsonString());
        Directory.Delete(Path.Combine(_w.Root, "backups"), true);

        var loaded = (await _w.NewStore().GetAsync(f.Document.Id))!;
        Assert.Equal((2, ViewOrdering.Manual, 0), (loaded.Document.SchemaVersion, loaded.Document.Views[0].Ordering, loaded.Document.Views[0].EntryOverrides.Count));
        Assert.Equal(6, (await _w.Browser.TimelineAsync(User, f.Document.Id, loaded.Document.Views[0].Id, null, 0, 50)).TotalRecordCount);
        var renamed = await _w.Store.UpdateAsync(f.Document.Id, loaded.ETag, d => _w.Views.UpdateView(d, d.Views[0].Id, new UpdateViewRequest("Renamed", null)));
        Assert.Equal(2, renamed.Document.SchemaVersion);
        Assert.DoesNotContain("\"ordering\"", File.ReadAllText(file));

        var chronological = await Edit(renamed, d => _w.Views.UpdateView(d, d.Views[0].Id, new UpdateViewRequest(null, null, ViewOrdering.Chronological)));
        Assert.Equal(3, chronological.Document.SchemaVersion);
        Assert.Contains("\"ordering\"", File.ReadAllText(file));
    }

    [Fact]
    public async Task TimelineHidesWhatTheUserCannotSeeAndIsEmptyWhenNothingIsVisible()
    {
        var f = await _w.Create("F", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", _movie.Id, null, null, null, null, null, null), _ => true));
        _w.Users.Visible.Remove(_movie.Id);

        Assert.Equal(6, (await _w.Browser.TimelineAsync(User, f.Document.Id, view, TimelineOrder.Manual, 0, 50)).TotalRecordCount);
        _w.Users.Visible.Remove(_kai.Id);
        await Assert.ThrowsAsync<FranchiseException>(() => _w.Browser.TimelineAsync(User, f.Document.Id, view, null, 0, 50));
        _ = new BaseItemDto();
    }
}
