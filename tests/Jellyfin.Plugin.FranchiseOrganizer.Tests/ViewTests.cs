using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 4: organizing entries across series, seasons, movies, specials and groups.</summary>
public sealed class ViewTests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();
    private readonly MediaItem _kai;
    private readonly MediaItem _super;

    public ViewTests()
    {
        _kai = _w.Series("Dragon Ball Kai", "1");
        _super = _w.Series("Dragon Ball Super", "2");
        _w.Users.AddSeasons(_kai.Id, 1, 2, 3, 4, 5, 6, 7);
        _w.Users.AddSeasons(_super.Id, 1, 2, 3, 4, 5);
        _w.Users.Names[_kai.Id] = "Dragon Ball Kai";
        _w.Users.Names[_super.Id] = "Dragon Ball Super";
    }

    public void Dispose() => _w.Dispose();

    private async Task<StoredFranchise> Franchise() => await _w.Create("Dragon Ball", _kai, _super);

    private async Task<StoredFranchise> Edit(StoredFranchise f, Func<FranchiseDocument, FranchiseDocument> change)
        => await _w.Store.UpdateAsync(f.Document.Id, f.ETag, change);

    private async Task<IReadOnlyList<SectionDto>> Sections(StoredFranchise f, bool? flat = null)
        => (await _w.Browser.SectionsAsync(User, f.Document.Id, f.Document.Views[0].Id, flat, 0, 200)).Items;

    private static string[] Names(IEnumerable<SectionDto> sections) => sections.Select(s => s.Name!).ToArray();

    private MediaItem Movie(string name = "Broly", string tmdb = "m1") => _w.Library.Add(name, MediaKind.Movie, ids: ("Tmdb", tmdb));

    private void Visible(MediaItem item, string name)
    {
        _w.Users.Visible.Add(item.Id);
        _w.Users.Names[item.Id] = name;
    }

    /// <summary>The headline requirement: seasons of two series side by side, hierarchy untouched.</summary>
    [Fact]
    public async Task FlatPresentationListsSeasonsOfBothSeriesDirectly()
    {
        var f = await Franchise();

        var flat = await Sections(f, flat: true);
        var grouped = await Sections(f, flat: false);

        Assert.Equal(12, flat.Count);
        Assert.Equal(new[] { "Season 1", "Season 2", "Season 3", "Season 4", "Season 5", "Season 6", "Season 7", "Season 1", "Season 2", "Season 3", "Season 4", "Season 5" }, Names(flat));
        Assert.All(flat, s => Assert.Equal(SectionKind.Season, s.Kind));
        Assert.Equal(f.Document.Views[0].Nodes[0].Id, flat[0].NodeId);
        Assert.Equal(f.Document.Views[0].Nodes[1].Id, flat[7].NodeId);
        Assert.Equal(2, grouped.Count);
        Assert.Equal(new[] { "Dragon Ball Kai", "Dragon Ball Super" }, Names(grouped));
        Assert.All(grouped, s => Assert.Equal(SectionKind.Series, s.Kind));
        // Original IDs: the entries are Jellyfin's own season items.
        Assert.Equal(_w.Users.SeasonsOf[_kai.Id].Select(s => s.Id), flat.Take(7).Select(s => s.Item!.Id));
    }

    [Fact]
    public async Task FlatSectionsPageAndListTheirEpisodes()
    {
        var f = await Franchise();
        var view = f.Document.Views[0];

        var page = await _w.Browser.SectionsAsync(User, f.Document.Id, view.Id, true, 5, 4);
        Assert.Equal((12, 5, 4), (page.TotalRecordCount, page.StartIndex, page.Items.Count));

        var episodes = await _w.Browser.ItemsAsync(User, f.Document.Id, view.Id, view.Nodes[1].Id, 2, 0, 50);
        Assert.Equal(_w.Users.EpisodesOf[_w.Users.SeasonsOf[_super.Id][1].Id].Select(e => e.Id), episodes.Items.Select(e => e.Id));
        var seasons = await _w.Browser.ItemsAsync(User, f.Document.Id, view.Id, view.Nodes[0].Id, null, 0, 50);
        Assert.Equal(7, seasons.TotalRecordCount);
    }

    [Fact]
    public async Task PositionNameNumberAndHiddenOverridesApplyWithoutChangingJellyfinData()
    {
        var f = await Franchise();
        var view = f.Document.Views[0];
        var (kaiNode, superNode) = (view.Nodes[0].Id, view.Nodes[1].Id);
        f = await Edit(f, d => _w.Views.SetOverride(d, view.Id, new SetOverrideRequest(superNode, 1, "Resurrection of F", 8, 0.5, null)));
        f = await Edit(f, d => _w.Views.SetOverride(d, view.Id, new SetOverrideRequest(kaiNode, 7, null, null, null, true)));

        var sections = await Sections(f, flat: true);

        Assert.Equal(11, sections.Count);
        var moved = sections[6]; // After Kai's remaining six seasons (all at rank 0), before Super's other seasons (rank 1).
        Assert.Equal((superNode, 1, "Resurrection of F", "Season 1", 8), (moved.NodeId, moved.SeasonNumber, moved.Name, moved.NativeName, moved.Number));
        Assert.Equal(new[] { "Season 5", "Season 6", "Resurrection of F", "Season 2" }, Names(sections.Skip(4).Take(4)));
        Assert.DoesNotContain(sections, s => s.NodeId == kaiNode && s.SeasonNumber == 7);
        Assert.Equal("Season 1", _w.Users.SeasonsOf[_super.Id][0].Name); // Jellyfin's data is not touched.
    }

    [Fact]
    public async Task SeasonsMoviesSpecialsAndGroupsMixAndKeepOrder()
    {
        var movie = Movie();
        var special = _w.Library.Add("Special", MediaKind.Episode, ids: ("Tvdb", "e1"));
        var ova = Movie("OVA", "m2");
        foreach (var (item, name) in new[] { (movie, "Broly"), (special, "Special"), (ova, "OVA") }) { Visible(item, name); }
        var f = await _w.Create("Dragon Ball", _kai);
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.RemoveNode(d, view, d.Views[0].Nodes[0].Id));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("season", _kai.Id, 1, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", movie.Id, null, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("season", _super.Id, 1, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("group", null, null, null, "Extras", GroupKind.Category, null, null), _ => true));
        var group = f.Document.Views[0].Nodes[^1].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", special.Id, null, EntryCategory.Special, null, null, group, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", ova.Id, null, EntryCategory.Ova, null, null, group, 0), _ => true));

        var sections = await Sections(f);

        Assert.Equal([SectionKind.Season, SectionKind.Item, SectionKind.Season, SectionKind.Group], sections.Select(s => s.Kind).ToArray());
        Assert.Equal(new[] { "Season 1", "Broly", "Season 1", "Extras" }, Names(sections));
        Assert.Equal((EntryCategory.Movie, 2), (sections[1].Category!.Value, sections[3].ItemCount!.Value));
        var inGroup = await _w.Browser.ItemsAsync(User, f.Document.Id, view, group, null, 0, 10);
        Assert.Equal(new[] { ova.Id, special.Id }, inGroup.Items.Select(i => i.Id).ToArray());
        Assert.Equal(new[] { "OVA", "Special" }, inGroup.Items.Select(i => i.Name!).ToArray());
        Assert.Equal(EntryCategory.Ova, ((ItemNode)((GroupNode)f.Document.Views[0].Nodes[^1]).Children[0]).Category);
    }

    [Fact]
    public async Task OnlyVisibleEntriesAreListedAndEmptyGroupsVanish()
    {
        var hidden = Movie("Hidden", "h");
        var f = await Franchise();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("group", null, null, null, "Secret", GroupKind.Arc, null, null), _ => true));
        var group = f.Document.Views[0].Nodes[^1].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", hidden.Id, null, null, null, null, group, null), _ => true));
        _w.Users.Visible.Remove(_super.Id);

        var sections = await Sections(f, flat: true);

        Assert.Equal(7, sections.Count);
        Assert.DoesNotContain(sections, s => s.Kind == SectionKind.Group);
        await Assert.ThrowsAsync<FranchiseException>(() => _w.Browser.ItemsAsync(User, f.Document.Id, view, group, null, 0, 10));
        _w.Users.Visible.Clear();
        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => _w.Browser.SectionsAsync(User, f.Document.Id, view, true, 0, 10));
        Assert.Equal(FranchiseError.NotFound, refusal.Error);
    }

    [Fact]
    public async Task EditorValidatesRequests()
    {
        var f = await Franchise();
        var view = f.Document.Views[0].Id;
        var movie = Movie();
        FranchiseError Refusal(Func<FranchiseDocument> edit) => Assert.Throws<FranchiseException>(edit).Error;
        var d = f.Document;
        AddNodeRequest Add(string? type, Guid? item = null, Guid? parent = null, string? name = null, int? season = null)
            => new(type, item, season, null, name, null, parent, null);

        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Add("bogus"), _ => true)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Add("item", Guid.NewGuid()), _ => true)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Add("item", movie.Id), _ => false)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Add("item", _kai.Id), _ => true)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Add("series", movie.Id), _ => true)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Add("season", _kai.Id), _ => true)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Add("group", name: " "), _ => true)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(d, view, Add("series", _kai.Id), _ => true))); // already there
        Assert.Equal(FranchiseError.NotFound, Refusal(() => _w.Views.AddNode(d, Guid.NewGuid(), Add("group", name: "x"), _ => true)));
        Assert.Equal(FranchiseError.NotFound, Refusal(() => _w.Views.AddNode(d, view, Add("item", movie.Id, Guid.NewGuid()), _ => true)));
        var withGroup = _w.Views.AddNode(d, view, Add("group", name: "G"), _ => true);
        var group = withGroup.Views[0].Nodes[^1].Id;
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.AddNode(withGroup, view, Add("group", parent: group, name: "nested"), _ => true)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.MoveNode(withGroup, view, withGroup.Views[0].Nodes[0].Id, new MoveNodeRequest(group, 0))));
        Assert.Equal(FranchiseError.NotFound, Refusal(() => _w.Views.RemoveNode(d, view, Guid.NewGuid())));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.DeleteView(d, view)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.CreateView(d, new CreateViewRequest("", null, null))));
        var badOverride = _w.Views.SetOverride(d, view, new SetOverrideRequest(Guid.NewGuid(), null, "x", null, null, null));
        await Assert.ThrowsAsync<FranchiseException>(() => _w.Store.UpdateAsync(f.Document.Id, f.ETag, _ => badOverride));
        var wrongKey = _w.Views.SetOverride(withGroup, view, new SetOverrideRequest(group, 3, "x", null, null, null));
        await Assert.ThrowsAsync<FranchiseException>(() => _w.Store.UpdateAsync(f.Document.Id, f.ETag, _ => wrongKey));
    }

    [Fact]
    public async Task RemovingEntriesPrunesUnusedSourcesAndOverrides()
    {
        var movie = Movie();
        var f = await Franchise();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", movie.Id, null, null, null, null, null, null), _ => true));
        var node = f.Document.Views[0].Nodes[^1].Id;
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(node, null, "Rename", null, null, null)));
        Assert.Equal(3, f.Document.Sources.Count);

        f = await Edit(f, d => _w.Views.RemoveNode(d, view, node));
        Assert.Equal(2, f.Document.Sources.Count);
        Assert.Empty(f.Document.Views[0].SectionOverrides);

        // Clearing an override: nothing set removes it.
        var series = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(series, 2, "x", null, null, null)));
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(series, 2, null, null, null, false)));
        Assert.Empty(f.Document.Views[0].SectionOverrides);

        // Removing a source through the franchise edit removes every node of it, in groups too.
        var item = Movie("X", "x");
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("group", null, null, null, "G", GroupKind.Category, null, null), _ => true));
        var group = f.Document.Views[0].Nodes[^1].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", item.Id, null, null, null, null, group, null), _ => true));
        f = await Edit(f, d => _w.Editor.Apply(d, d.Name, d.Sources.Where(s => s.Ref.LastItemId != item.Id).Select(s => (SourceInput?)new SourceInput(s.Id, null)).ToList(), _ => true));
        Assert.Empty(((GroupNode)f.Document.Views[0].Nodes[^1]).Children);
    }

    [Fact]
    public async Task ViewsCanBeCreatedCopiedChangedAndDeleted()
    {
        var f = await Franchise();
        var first = f.Document.Views[0];
        f = await Edit(f, d => _w.Views.SetOverride(d, first.Id, new SetOverrideRequest(first.Nodes[0].Id, 1, "One", null, null, null)));
        f = await Edit(f, d => _w.Views.CreateView(d, new CreateViewRequest("Broadcast", Presentation.Flat, first.Id)));
        var copy = f.Document.Views[1];

        Assert.Equal((Presentation.Flat, 2), (copy.Presentation, copy.Nodes.Count));
        Assert.DoesNotContain(copy.Nodes, n => first.Nodes.Any(o => o.Id == n.Id));
        Assert.Equal(copy.Nodes[0].Id, Assert.Single(copy.SectionOverrides).Key.NodeId);
        f = await Edit(f, d => _w.Views.UpdateView(d, copy.Id, new UpdateViewRequest("Chronological", Presentation.Grouped)));
        Assert.Equal(("Chronological", Presentation.Grouped), (f.Document.Views[1].Name, f.Document.Views[1].Presentation));
        f = await Edit(f, d => _w.Views.DeleteView(d, copy.Id));
        Assert.Single(f.Document.Views);
        Assert.Equal(2, f.Document.Sources.Count);
    }

    [Fact]
    public async Task MoveReordersAndMovesItemsBetweenGroupAndTopLevel()
    {
        var a = Movie("A", "a");
        var f = await Franchise();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", a.Id, null, null, null, null, null, 0), _ => true));
        var node = f.Document.Views[0].Nodes[0].Id;
        Assert.IsType<ItemNode>(f.Document.Views[0].Nodes[0]);

        f = await Edit(f, d => _w.Views.MoveNode(d, view, node, new MoveNodeRequest(null, 99)));
        Assert.Equal(node, f.Document.Views[0].Nodes[^1].Id);
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("group", null, null, null, "G", GroupKind.Category, null, 0), _ => true));
        var group = f.Document.Views[0].Nodes[0].Id;
        f = await Edit(f, d => _w.Views.MoveNode(d, view, node, new MoveNodeRequest(group, 0)));
        Assert.Equal(node, Assert.Single(((GroupNode)f.Document.Views[0].Nodes[0]).Children).Id);
        Assert.Equal(3, f.Document.Views[0].Nodes.Count); // the group and the two series
        f = await Edit(f, d => _w.Views.MoveNode(d, view, node, new MoveNodeRequest(null, 0)));
        Assert.Equal(node, f.Document.Views[0].Nodes[0].Id);
    }

    [Fact]
    public async Task EveryNodeTypeSurvivesSaveAndReload()
    {
        var movie = Movie();
        var f = await Franchise();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("season", _kai.Id, 3, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", movie.Id, null, EntryCategory.Featurette, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("group", null, null, null, "Arc", GroupKind.VirtualSeason, null, null), _ => true));
        f = await Edit(f, d => _w.Views.SetOverride(d, view, new SetOverrideRequest(d.Views[0].Nodes[0].Id, 2, "Two", 2, 1.5, true)));

        var loaded = (await _w.NewStore().GetAsync(f.Document.Id))!;

        Assert.Equal(f.ETag, loaded.ETag);
        Assert.Equal([typeof(SeriesNode), typeof(SeriesNode), typeof(SeasonNode), typeof(ItemNode), typeof(GroupNode)], loaded.Document.Views[0].Nodes.Select(n => n.GetType()).ToArray());
        Assert.Equal(EntryCategory.Featurette, ((ItemNode)loaded.Document.Views[0].Nodes[3]).Category);
        Assert.Equal(f.Document.Views[0].SectionOverrides, loaded.Document.Views[0].SectionOverrides);
        Assert.Equal(2, loaded.Document.SchemaVersion); // Season, item and group nodes need 2; nothing here needs 3.
    }

    /// <summary>The migration: a version 1 file keeps loading, and its first edit writes version 2.</summary>
    [Fact]
    public async Task VersionOneFilesLoadUnchangedAndStayVersionOneUntilAnEditNeedsMore()
    {
        var f = await Franchise();
        var file = _w.MainFile(f.Document.Id);
        Assert.Equal(1, f.Document.SchemaVersion); // Series only: the lowest schema.
        Assert.DoesNotContain("\"ordering\"", File.ReadAllText(file)); // Builds that predate schema 3 reject unknown members.
        Assert.DoesNotContain("\"entryOverrides\"", File.ReadAllText(file));
        var v1 = File.ReadAllText(file);
        Directory.Delete(Path.Combine(_w.Root, "backups"), true);

        var loaded = (await _w.NewStore().GetAsync(f.Document.Id))!;
        Assert.Equal(1, loaded.Document.SchemaVersion);
        Assert.Equal(v1, File.ReadAllText(file)); // Reading changes nothing.
        Assert.Equal(ProjectionStatus.InSync, (await _w.Reconciler.RunAsync()).Franchises[0].Status);

        var renamed = await _w.Store.UpdateAsync(f.Document.Id, (await _w.Store.GetAsync(f.Document.Id))!.ETag, d => d with { Name = "Dragon Ball 2" });
        Assert.Equal(1, renamed.Document.SchemaVersion);

        var movie = Movie();
        var edited = await Edit(renamed, d => _w.Views.AddNode(d, d.Views[0].Id, new AddNodeRequest("item", movie.Id, null, null, null, null, null, null), _ => true));
        Assert.Equal(2, edited.Document.SchemaVersion);
        Assert.Contains("\"schemaVersion\": 2", File.ReadAllText(file));
    }

    [Fact]
    public void ValidatorRejectsInconsistentNodes()
    {
        var movie = _w.Library.Add("M", MediaKind.Movie);
        var draft = _w.Draft("X", _kai);
        var seriesSource = draft.Sources[0].Id;
        var view = draft.Views[0];
        string? Problem(FranchiseView v) => DocumentValidator.Validate(draft with { Revision = 1, Views = [v] }, draft.Id);

        Assert.Null(Problem(view));
        Assert.Equal("node refers to a source of the wrong kind", Problem(view with { Nodes = [new ItemNode { Id = Guid.NewGuid(), SourceId = seriesSource }] }));
        Assert.Equal("node refers to unknown source", Problem(view with { Nodes = [new ItemNode { Id = Guid.NewGuid(), SourceId = Guid.NewGuid() }] }));
        var dup = Guid.NewGuid();
        Assert.Equal("duplicate node id", Problem(view with { Nodes = [new SeriesNode { Id = dup, SourceId = seriesSource }, new SeasonNode { Id = dup, SourceId = seriesSource, SeasonNumber = 1 }] }));
        Assert.Equal("invalid node", Problem(view with { Nodes = [new GroupNode { Id = Guid.NewGuid(), Name = "", Kind = GroupKind.Arc, Children = [] }] }));
        Assert.Equal("invalid node", Problem(view with { Nodes = [new SeasonNode { Id = Guid.NewGuid(), SourceId = seriesSource, SeasonNumber = -1001 }] }));
        Assert.Equal("too many nodes", Problem(view with { Nodes = Enumerable.Range(0, DocumentValidator.MaxNodes + 1).Select(_ => (ViewNode)new SeasonNode { Id = Guid.NewGuid(), SourceId = seriesSource, SeasonNumber = 1 }).ToList() }));
        Assert.NotNull(movie);
    }

    /// <summary>Items and special episodes are franchise entries but only series and movies join the collection.</summary>
    [Fact]
    public async Task OnlySeriesAndMoviesAreCollectionMembers()
    {
        var movie = Movie();
        var special = _w.Library.Add("Special", MediaKind.Episode, ids: ("Tvdb", "e1"));
        var f = await Franchise();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", movie.Id, null, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", special.Id, null, EntryCategory.Special, null, null, null, null), _ => true));

        var result = await _w.Projector.SyncAsync(f.Document.Id);

        Assert.Equal(ProjectionStatus.InSync, result.Status);
        Assert.Equal(new[] { _kai.Id, _super.Id, movie.Id }.Order(), Assert.Single(_w.Collections.Sets.Values).MemberIds.Order());
    }

    /// <summary>Reference recovery for the new kinds: the same rules as series (D-028).</summary>
    [Fact]
    public async Task RenamedMovieAndEpisodeNeedApprovalAndEntriesSurvive()
    {
        var movie = Movie();
        var special = _w.Library.Add("Special", MediaKind.Episode, path: "/media/s1", ids: ("Tvdb", "e1"));
        var f = await Franchise();
        var view = f.Document.Views[0].Id;
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", movie.Id, null, null, null, null, null, null), _ => true));
        f = await Edit(f, d => _w.Views.AddNode(d, view, new AddNodeRequest("item", special.Id, null, null, null, null, null, null), _ => true));
        await _w.Reconciler.RunAsync();
        var nodes = f.Document.Views[0].Nodes.Select(n => n.Id).ToArray();

        _w.Library.Items.Remove(movie);
        _w.Library.Items.Remove(special);
        var movedMovie = _w.Library.Add("Broly", MediaKind.Movie, path: "/media/other/broly", ids: ("Tmdb", "m1"));
        var movedSpecial = _w.Library.Add("Special", MediaKind.Episode, path: "/media/s2", ids: ("Tvdb", "e1"));
        var state = Assert.Single((await _w.Reconciler.RunAsync()).Franchises);

        Assert.Equal(2, state.Unresolved.Count(u => u.Reason == UnresolvedReason.ReplacementCandidate));
        Assert.Equal(nodes, (await _w.Store.GetAsync(f.Document.Id))!.Document.Views[0].Nodes.Select(n => n.Id).ToArray());

        // Approval re-points the sources; the entries (and their overrides, categories and order) stay.
        var current = (await _w.Store.GetAsync(f.Document.Id))!;
        var edited = await _w.Store.UpdateAsync(f.Document.Id, current.ETag, d => _w.Editor.Apply(
            d, d.Name, d.Sources.Select(s => (SourceInput?)new SourceInput(s.Id, s.Ref.LastItemId == movie.Id ? movedMovie.Id : s.Ref.LastItemId == special.Id ? movedSpecial.Id : null)).ToList(), _ => true));
        Assert.Equal(nodes, edited.Document.Views[0].Nodes.Select(n => n.Id).ToArray());
        Assert.Equal(ProjectionStatus.InSync, Assert.Single((await _w.Reconciler.RunAsync()).Franchises).Status);
    }

    [Fact]
    public void EpisodeReferencesFollowTheSameResolutionRules()
    {
        var resolver = new ReferenceResolver(_w.Library);
        var episode = _w.Library.Add("E", MediaKind.Episode, path: "/media/e", ids: ("Tvdb", "9"));
        var reference = episode.ToRef();
        Assert.Equal(ResolutionStatus.Resolved, resolver.Resolve(reference).Status);
        _w.Library.Items.Remove(episode);
        var moved = _w.Library.Add("E", MediaKind.Episode, path: "/media/e2", ids: ("Tvdb", "9"));
        Assert.Equal((ResolutionStatus.ReplacementCandidate, moved.Id), (resolver.Resolve(reference).Status, resolver.Resolve(reference).Candidates[0].Id));
        Assert.Equal(ResolutionStatus.Missing, resolver.Resolve(reference with { ProviderIds = new Dictionary<string, string>(), Path = "/media/none" }).Status);
        _ = JsonSerializer.Serialize(reference);
    }
}
