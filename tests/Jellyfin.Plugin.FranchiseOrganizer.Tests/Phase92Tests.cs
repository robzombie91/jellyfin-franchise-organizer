using System.Reflection;
using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Common.Api;
using MediaBrowser.Model.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.2: draft application (preview and atomic save share one path), diagnostics, and per-user viewing preferences.</summary>
public sealed class Phase92Tests : IDisposable
{
    private static readonly Guid Admin = Guid.NewGuid();
    private readonly World _w = new();
    private readonly DraftService _draft;
    private readonly UserPreferenceStore _prefs;

    public Phase92Tests()
    {
        _draft = new DraftService(_w.Views);
        _prefs = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance);
    }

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

    private static DraftOperation Op(string op, Guid? view = null, Guid? node = null) => new() { Op = op, ViewId = view, NodeId = node };

    // ---- draft application

    [Fact]
    public async Task ADraftUsesTheIdsItChoosesSoLaterStepsCanReferToEarlierOnes()
    {
        var show = MakeSeries("Show", "1", (1, 3));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var group = Guid.NewGuid();
        var item = Guid.NewGuid();
        var ops = new[]
        {
            Op("addNode", view, group) with { Type = "group", Name = "Films", GroupKind = GroupKind.Arc },
            Op("addNode", view, item) with { Type = "item", ItemId = movie.Id, ParentGroupId = group },
            Op("setAnchor", view, item) with { SeriesItemId = show.Id, Season = 1, Episode = 2, Placement = AnchorPlacement.After }
        };

        var applied = _draft.Apply(f.Document, ops, _ => true, false);

        Assert.Empty(applied.Failures);
        Assert.Null(applied.Invalid);
        var g = Assert.IsType<GroupNode>(applied.Document.Views[0].Nodes.Single(n => n.Id == group));
        Assert.Equal(item, Assert.Single(g.Children).Id);
        Assert.NotNull(g.Children[0].Anchor);
    }

    // M1: the editor's warning ("which members leave the franchise") mirrors this rule: tests/web/removal.test.mjs has the same cases.
    [Fact]
    public async Task RemovingAGroupRemovesItsEntriesAndOnlyMembersNothingElseUsesLeaveTheFranchise()
    {
        var show = MakeSeries("Show", "1", (1, 3));
        var (a, b, c) = (MakeMovie("A"), MakeMovie("B"), MakeMovie("C"));
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var (group, ia, ib, ic, second) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var built = _draft.Apply(f.Document, new[]
        {
            Op("addNode", view, group) with { Type = "group", Name = "Films", GroupKind = GroupKind.Category },
            Op("addNode", view, ia) with { Type = "item", ItemId = a.Id, ParentGroupId = group },
            Op("addNode", view, ib) with { Type = "item", ItemId = b.Id, ParentGroupId = group },
            Op("addNode", view, ic) with { Type = "item", ItemId = c.Id, ParentGroupId = group },
            Op("createView", second) with { Name = "Other" },
            Op("addNode", second, Guid.NewGuid()) with { Type = "item", ItemId = b.Id },                       // B is also used by another order: it stays
        }, _ => true, false).Document;
        Assert.Equal(4, built.Sources.Count);

        var removed = _draft.Apply(built, [Op("removeNode", view, group)], _ => true, false).Document;

        Assert.DoesNotContain(removed.Views[0].Nodes, n => n.Id == group);
        Assert.Equal(2, removed.Sources.Count);                                                                // the show and B; A and C left with the group
        Assert.Equal(new[] { "B", "Show" }, removed.Sources.Select(x => x.Ref.Title).Order().ToArray());
    }

    [Fact]
    public async Task AnAnchorKeepsItsSeriesAsAMemberWhileAnEntryIsAnchoredToIt()
    {
        var show = MakeSeries("Show", "1", (1, 3));
        var film = MakeMovie("Film");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var (series, item) = (f.Document.Views[0].Nodes.OfType<SeriesNode>().Single().Id, Guid.NewGuid());
        var anchored = _draft.Apply(f.Document, new[]
        {
            Op("addNode", view, item) with { Type = "item", ItemId = film.Id },
            Op("setAnchor", view, item) with { SeriesItemId = show.Id, Season = 1, Episode = 2, Placement = AnchorPlacement.After }
        }, _ => true, false).Document;

        var withoutSeriesEntry = _draft.Apply(anchored, [Op("removeNode", view, series)], _ => true, false).Document;
        Assert.Equal(2, withoutSeriesEntry.Sources.Count);                                                     // the show stays: the film is anchored to it

        var withoutBoth = _draft.Apply(withoutSeriesEntry, [Op("removeNode", view, item)], _ => true, false).Document;
        Assert.Empty(withoutBoth.Sources);
    }

    [Fact]
    public async Task ADraftThatCannotApplyStopsAtTheFirstFailureOrSkipsAsAsked()
    {
        var show = MakeSeries("Show", "1", (1, 2));
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var ops = new[] { Op("removeNode", view, Guid.NewGuid()), Op("updateView", view) with { Name = "Renamed" } };

        var stopped = _draft.Apply(f.Document, ops, _ => true, false);
        var skipped = _draft.Apply(f.Document, ops, _ => true, true);

        Assert.Single(stopped.Failures);
        Assert.NotEqual("Renamed", stopped.Document.Views[0].Name);   // it stopped before the second step
        Assert.Single(skipped.Failures);
        Assert.Equal("Renamed", skipped.Document.Views[0].Name);
    }

    [Fact]
    public async Task AnUnknownOperationAndAnOversizedDraftAreRefused()
    {
        var f = await _w.Create("F", MakeSeries("Show", "1", (1, 1)));
        var unknown = _draft.Apply(f.Document, [Op("explode")], _ => true, false);
        Assert.Contains("Unknown operation", Assert.Single(unknown.Failures).Message);
        var big = Enumerable.Range(0, DraftService.MaxOperations + 1).Select(_ => Op("setDefaultView", f.Document.Views[0].Id)).ToList();
        Assert.Equal(FranchiseError.Invalid, Assert.Throws<FranchiseException>(() => _draft.Apply(f.Document, big, _ => true, false)).Error);
    }

    [Fact]
    public async Task AnItemTheCallerCannotSeeCannotBeAddedByADraft()
    {
        var show = MakeSeries("Show", "1", (1, 1));
        var secret = MakeMovie("Secret");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var applied = _draft.Apply(f.Document, [Op("addNode", view) with { Type = "item", ItemId = secret.Id }], id => id != secret.Id, false);
        Assert.Single(applied.Failures);
        Assert.DoesNotContain(applied.Document.Sources, s => s.Ref.LastItemId == secret.Id);
    }

    [Fact]
    public async Task SettingTheDefaultOrderMovesItFirstAndKeepsEverythingElse()
    {
        var show = MakeSeries("Show", "1", (1, 2));
        var f = await _w.Create("F", show);
        var first = f.Document.Views[0].Id;
        var second = Guid.NewGuid();
        var applied = _draft.Apply(f.Document, [Op("createView", second) with { Name = "Release", CopyFromViewId = first }, Op("setDefaultView", second)], _ => true, false);
        Assert.Equal([second, first], applied.Document.Views.Select(v => v.Id));
        Assert.Equal(f.Document.Views[0].Nodes.Count, applied.Document.Views[1].Nodes.Count);
        Assert.Equal(f.Document.Sources.Count, applied.Document.Sources.Count);
    }

    [Fact]
    public async Task UpdatingAnEntryChangesOnlyItsLabelOrAGroupsNameAndKind()
    {
        var movie = MakeMovie("Film");
        var show = MakeSeries("Show", "1", (1, 1));
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var item = Guid.NewGuid();
        var group = Guid.NewGuid();
        var doc = _draft.Apply(f.Document, [Op("addNode", view, item) with { Type = "item", ItemId = movie.Id, Category = EntryCategory.Movie }, Op("addNode", view, group) with { Type = "group", Name = "A", GroupKind = GroupKind.Arc }], _ => true, false).Document;
        doc = _draft.ApplyOne(doc, Op("updateNode", view, item) with { Category = EntryCategory.Special }, _ => true);
        doc = _draft.ApplyOne(doc, Op("updateNode", view, group) with { Name = "B" }, _ => true);
        Assert.Equal(EntryCategory.Special, ((ItemNode)doc.Views[0].Nodes.Single(n => n.Id == item)).Category);
        Assert.Equal("B", ((GroupNode)doc.Views[0].Nodes.Single(n => n.Id == group)).Name);
        Assert.Throws<FranchiseException>(() => _draft.ApplyOne(doc, Op("updateNode", view, item) with { Name = "nope" }, _ => true));
    }

    [Fact]
    public async Task SavingADraftIsAtomicAndNeedsTheCurrentETag()
    {
        var show = MakeSeries("Show", "1", (1, 2));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var good = new[] { Op("addNode", view) with { Type = "item", ItemId = movie.Id } };
        var bad = new[] { Op("addNode", view) with { Type = "item", ItemId = movie.Id }, Op("removeNode", view, Guid.NewGuid()) };

        await Assert.ThrowsAsync<FranchiseException>(() => _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => Throwing(_draft.Apply(d, bad, _ => true, false))));
        Assert.Equal(f.ETag, (await _w.Store.GetAsync(f.Document.Id))!.ETag);   // nothing was written

        await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => Throwing(_draft.Apply(d, good, _ => true, false)));
        var stale = await Assert.ThrowsAsync<FranchiseException>(() => _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => d));
        Assert.Equal(FranchiseError.PreconditionFailed, stale.Error);
        Assert.Equal(2, (await _w.Store.GetAsync(f.Document.Id))!.Document.Views[0].Nodes.Count);
    }

    private static FranchiseDocument Throwing(DraftApplied applied)
        => applied.Failures.Count > 0 ? throw new FranchiseException(FranchiseError.Invalid, applied.Failures[0].Message) : applied.Document;

    // ---- preview == saved

    [Fact]
    public async Task APreviewOfADraftEqualsTheTimelineOfTheSavedResult()
    {
        var show = MakeSeries("Show", "1", (1, 5), (2, 5));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var node = f.Document.Views[0].Nodes[0].Id;
        var item = Guid.NewGuid();
        var ops = new[]
        {
            Op("addNode", view, item) with { Type = "item", ItemId = movie.Id },
            Op("setAnchor", view, item) with { SeriesItemId = show.Id, Season = 1, Episode = 3, Placement = AnchorPlacement.After },
            Op("setEntryOverride", view, node) with { Season = 2, Episode = 2, Hidden = true }
        };
        var applied = _draft.Apply(f.Document, ops, _ => true, false);
        var preview = _w.Browser.PreviewTimeline(Admin, applied.Document, applied.Document.Views[0], TimelineOrder.Manual, 0, 200);

        var saved = await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => Throwing(_draft.Apply(d, ops, _ => true, false)));
        var real = await _w.Browser.TimelineAsync(Admin, saved.Document.Id, saved.Document.Views[0].Id, TimelineOrder.Manual, 0, 200);

        Assert.Equal(real.TotalRecordCount, preview.TotalRecordCount);
        Assert.Equal(real.Items.Select(i => i.Item?.Id), preview.Items.Select(i => i.Item?.Id));
        Assert.Equal(10 - 1 + 1, preview.TotalRecordCount);
    }

    [Fact]
    public async Task APreviewWritesNothing()
    {
        var show = MakeSeries("Show", "1", (1, 2));
        var f = await _w.Create("F", show);
        var before = File.ReadAllBytes(_w.MainFile(f.Document.Id));
        var files = Directory.EnumerateFiles(_w.Root, "*", SearchOption.AllDirectories).Count();
        var applied = _draft.Apply(f.Document, [Op("updateView", f.Document.Views[0].Id) with { Name = "Draft only" }], _ => true, false);
        _w.Browser.PreviewTimeline(Admin, applied.Document, applied.Document.Views[0], null, 0, 50);
        Assert.Equal(before, File.ReadAllBytes(_w.MainFile(f.Document.Id)));
        Assert.Equal(files, Directory.EnumerateFiles(_w.Root, "*", SearchOption.AllDirectories).Count());
        Assert.Empty(_w.Collections.Writes);
        Assert.Empty(_w.Collections.Sets);
    }

    // ---- diagnostics

    private DraftDiagnostics Diagnostics() => new(_w.Browser, _w.Resolver, _w.Users);

    [Fact]
    public async Task AnAnchorWhoseSeasonIsNotInTheOrderIsAWarningNotAnErrorAndNothingIsDiscarded()
    {
        var show = MakeSeries("Show", "1", (1, 3), (2, 3));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var seriesNode = f.Document.Views[0].Nodes[0].Id;
        var item = Guid.NewGuid();
        var doc = _draft.Apply(f.Document, [Op("addNode", view, item) with { Type = "item", ItemId = movie.Id }, Op("setAnchor", view, item) with { SeriesItemId = show.Id, Season = 2, Episode = 1, Placement = AnchorPlacement.After },
            Op("setOverride", view, seriesNode) with { SeasonNumber = 2, Hidden = true }], _ => true, false).Document;

        var problems = Diagnostics().Analyze(Admin, doc);

        var p = Assert.Single(problems, x => x.Code == "AnchorHostNotInView");
        Assert.Equal("warning", p.Severity);
        Assert.Equal(item, p.NodeId);
        Assert.NotNull(((ItemNode)doc.Views[0].Nodes.Single(n => n.Id == item)).Anchor);   // kept as written
    }

    [Fact]
    public async Task DuplicatesEmptyGroupsEmptyOrdersAndMissingSeasonsAreReported()
    {
        var show = MakeSeries("Show", "1", (1, 3));
        var movie = MakeMovie("Film");
        var f = await _w.Create("F", show);
        var view = f.Document.Views[0].Id;
        var empty = Guid.NewGuid();
        var once = _draft.Apply(f.Document, [Op("addNode", view) with { Type = "item", ItemId = movie.Id }], _ => true, false).Document;
        var added = once.Views[0].Nodes.OfType<ItemNode>().Single();
        Assert.Throws<FranchiseException>(() => _draft.ApplyOne(once, Op("addNode", view) with { Type = "item", ItemId = movie.Id }, _ => true));   // the editor refuses a repeat...
        once = once with { Views = [once.Views[0] with { Nodes = [.. once.Views[0].Nodes, added with { Id = Guid.NewGuid() }] }] };            // ...but older or hand-made documents can hold one
        var doc = _draft.Apply(once, [
            Op("addNode", view) with { Type = "group", Name = "Nothing", GroupKind = GroupKind.Arc }, Op("addNode", view) with { Type = "season", ItemId = show.Id, SeasonNumber = 9 },
            Op("createView", empty) with { Name = "Blank" }], _ => true, false).Document;

        var codes = Diagnostics().Analyze(Admin, doc).Select(p => p.Code).ToList();

        Assert.Contains("DuplicateEntry", codes);
        Assert.Contains("GroupEmpty", codes);
        Assert.Contains("SeasonMissing", codes);
        Assert.Contains("ViewEmpty", codes);
    }

    // ---- preferences

    // A client that has just read the state and writes on top of it (revision as the server last reported).
    private PreferenceWrite Put(Guid user, Guid franchise, Guid? view, string? mode) => _prefs.Set(user, franchise, view, mode, _prefs.State(user, franchise).Rev, DateTime.UtcNow);

    [Fact]
    public void PreferencesAreKeptPerUserAndPerFranchiseAndPartialSavesKeepTheOtherField()
    {
        var (a, b, f1, f2, v1, v2) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var now = DateTime.UtcNow;
        Put(a, f1, v1, null);
        Put(a, f1, null, "chronological");
        Put(a, f2, v2, "grouped");
        Put(b, f1, v2, "flat");

        Assert.Equal((v1, "chronological"), (_prefs.Get(a, f1)!.ViewId, _prefs.Get(a, f1)!.Mode));
        Assert.Equal((v2, "grouped"), (_prefs.Get(a, f2)!.ViewId, _prefs.Get(a, f2)!.Mode));
        Assert.Equal((v2, "flat"), (_prefs.Get(b, f1)!.ViewId, _prefs.Get(b, f1)!.Mode));
        Assert.Null(_prefs.Get(b, f2));
        // survives a restart: a new store reads the same files
        var again = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance);
        Assert.Equal(v1, again.Get(a, f1)!.ViewId);
    }

    [Fact]
    public void SavingTheSameChoiceAgainDoesNotWriteTheFile()
    {
        var (u, f, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Put(u, f, v, "flat");
        var path = Path.Combine(_w.Root, "preferences", u.ToString("N") + ".json");
        File.SetLastWriteTimeUtc(path, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Put(u, f, v, "flat");
        Assert.Equal(new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void ABadModeOrAnEmptyViewIdIsRefusedAndClearForgets()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Throws<FranchiseException>(() => _prefs.Set(u, f, null, "sideways", 0, DateTime.UtcNow));
        Assert.Throws<FranchiseException>(() => _prefs.Set(u, f, Guid.Empty, null, 0, DateTime.UtcNow));
        Put(u, f, null, "manual");
        var reset = _prefs.Clear(u, f, _prefs.State(u, f).Rev, DateTime.UtcNow);
        Assert.True(reset.Applied);
        Assert.Null(_prefs.Get(u, f));
        Assert.Equal(2, reset.Current.Rev);   // the reset is a change of its own: the revision survives it
        var again = _prefs.Clear(u, f, 2, DateTime.UtcNow);
        Assert.True(again.Applied);
        Assert.Equal(2, again.Current.Rev);   // forgetting what is already forgotten changes nothing
    }

    [Fact]
    public void ADeletedFranchiseTakesEveryUsersChoiceWithItAndLeavesOthers()
    {
        var (a, b, gone, kept) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        foreach (var user in new[] { a, b }) { Put(user, gone, null, "flat"); Put(user, kept, null, "grouped"); }
        _prefs.ForgetFranchise(gone);
        Assert.All(new[] { a, b }, user => { Assert.Null(_prefs.Get(user, gone)); Assert.Equal("grouped", _prefs.Get(user, kept)!.Mode); });
    }

    [Fact]
    public void FilesOfUsersThatNoLongerExistAreSetAsideNotDeletedAndAnUnresolvedUserListTouchesNothing()
    {
        var (here, away) = (Guid.NewGuid(), Guid.NewGuid());
        var f = Guid.NewGuid();
        Put(here, f, null, "flat");
        Put(away, f, null, "grouped");
        var folder = Path.Combine(_w.Root, "preferences");

        Assert.Equal(0, _prefs.QuarantineUnknownUsers([], DateTime.UtcNow));   // the list could not be read, or is empty: identities are unresolved
        Assert.True(File.Exists(Path.Combine(folder, away.ToString("N") + ".json")));

        Assert.Equal(1, _prefs.QuarantineUnknownUsers([here], new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc)));
        Assert.False(File.Exists(Path.Combine(folder, away.ToString("N") + ".json")));
        Assert.True(File.Exists(Path.Combine(folder, here.ToString("N") + ".json")));
        var kept = Path.Combine(folder, "quarantine", away.ToString("N") + ".20261205100000.json");
        Assert.Contains("grouped", File.ReadAllText(kept));   // the content is intact: moved back, it is the user's choice again
        Assert.Null(_prefs.Get(away, f));
        Assert.Equal("flat", _prefs.Get(here, f)!.Mode);
        Assert.Equal(0, _prefs.QuarantineUnknownUsers([here], DateTime.UtcNow));   // idempotent
    }

    [Fact]
    public void AnUnreadableFileIsNeverReplacedAndReadsAsNoChoice()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        var folder = Path.Combine(_w.Root, "preferences");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, u.ToString("N") + ".json");
        File.WriteAllText(path, "{ not json");

        Assert.Null(_prefs.Get(u, f));
        Assert.Equal(FranchiseError.Conflict, Assert.Throws<FranchiseException>(() => _prefs.Set(u, f, null, "flat", 0, DateTime.UtcNow)).Error);
        Assert.Equal("{ not json", File.ReadAllText(path));
        Assert.True(File.Exists(path + ".unreadable"));
    }

    [Fact]
    public void ANewerSchemaIsTreatedAsUnreadableRatherThanOverwritten()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(_w.Root, "preferences"));
        var path = Path.Combine(_w.Root, "preferences", u.ToString("N") + ".json");
        File.WriteAllText(path, "{\"schemaVersion\": 99, \"franchises\": {}}");
        Assert.Throws<FranchiseException>(() => _prefs.Set(u, f, null, "flat", 0, DateTime.UtcNow));
        Assert.Contains("99", File.ReadAllText(path));
    }

    [Fact]
    public async Task SavingAPreferenceNeverChangesTheFranchiseDocumentOrItsETag()
    {
        var f = await _w.Create("F", MakeSeries("Show", "1", (1, 1)));
        var before = File.ReadAllBytes(_w.MainFile(f.Document.Id));
        Put(Guid.NewGuid(), f.Document.Id, f.Document.Views[0].Id, "manual");
        Assert.Equal(before, File.ReadAllBytes(_w.MainFile(f.Document.Id)));
        Assert.Equal(f.ETag, (await _w.Store.GetAsync(f.Document.Id))!.ETag);
    }

    [Fact]
    public async Task ThePreferenceEndpointUsesTheAuthenticatedUserAndRejectsUnknownOrdersAndApiKeys()
    {
        var show = MakeSeries("Show", "1", (1, 1));
        var f = await _w.Create("F", show);
        _w.Users.Visible.Add(show.Id);
        var user = Guid.NewGuid();
        var controller = new PreferencesController(_prefs, _w.Browser) { ControllerContext = ContextFor(user) };
        var order = f.Document.Views[0].Id;

        var saved = (await controller.Put(f.Document.Id, new PreferenceRequest(order, "chronological", 0))).Value!;
        Assert.Equal((order, "chronological", false, 1L), (saved.ViewId, saved.Mode, saved.Stale, saved.Rev));
        Assert.Equal("chronological", _prefs.Get(user, f.Document.Id)!.Mode);
        Assert.Null(_prefs.Get(Guid.NewGuid(), f.Document.Id));   // another user sees nothing

        await Assert.ThrowsAsync<FranchiseException>(() => controller.Put(f.Document.Id, new PreferenceRequest(Guid.NewGuid(), null, 1)));
        await Assert.ThrowsAsync<FranchiseException>(() => controller.Put(f.Document.Id, new PreferenceRequest(null, null, 1)));
        var apiKey = new PreferencesController(_prefs, _w.Browser) { ControllerContext = ContextFor(null) };
        await Assert.ThrowsAsync<FranchiseException>(() => apiKey.Get(f.Document.Id));
    }

    [Fact]
    public async Task ADeletedOrderIsReportedStaleAndNotReturnedAsTheChoice()
    {
        var show = MakeSeries("Show", "1", (1, 1));
        var f = await _w.Create("F", show);
        _w.Users.Visible.Add(show.Id);
        var user = Guid.NewGuid();
        var second = Guid.NewGuid();
        var withTwo = await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => _draft.Apply(d, [Op("createView", second) with { Name = "B" }], _ => true, false).Document);
        var controller = new PreferencesController(_prefs, _w.Browser) { ControllerContext = ContextFor(user) };
        await controller.Put(f.Document.Id, new PreferenceRequest(second, "manual", 0));
        await _w.Store.UpdateAsync(f.Document.Id, withTwo.ETag, d => _w.Views.DeleteView(d, second));

        var got = (await controller.Get(f.Document.Id)).Value!;

        Assert.Null(got.ViewId);
        Assert.True(got.Stale);
        Assert.Equal("manual", got.Mode);   // the mode survives; only the missing order is dropped
    }

    [Fact]
    public void AWriteBasedOnAnOldRevisionIsRefusedWhateverItsClockSaysAndTheCurrentStateIsReturned()
    {
        var (u, f, v1, v2) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var first = _prefs.Set(u, f, v2, "manual", 0, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));   // a device whose clock is far in the past is accepted first
        Assert.True(first.Applied);
        var late = _prefs.Set(u, f, v1, "flat", 0, new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc));       // one whose clock is far ahead, based on the old revision, is not
        Assert.False(late.Applied);
        Assert.Equal((v2, "manual", 1L), (late.Current.ViewId, late.Current.Mode, late.Current.Rev));
        Assert.Equal((v2, "manual"), (_prefs.Get(u, f)!.ViewId, _prefs.Get(u, f)!.Mode));
        var again = _prefs.Set(u, f, v1, null, late.Current.Rev, DateTime.UtcNow);                              // after adopting the state, a deliberate choice is accepted
        Assert.True(again.Applied);
        Assert.Equal((v1, 2L), (again.Current.ViewId, again.Current.Rev));
    }

    [Fact]
    public void TwoDevicesReadingTheSameRevisionAreOrderedByArrivalOnlyAndTheSecondIsRefused()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        var (readA, readB) = (_prefs.State(u, f).Rev, _prefs.State(u, f).Rev);
        Assert.True(_prefs.Set(u, f, null, "chronological", readA, DateTime.UtcNow).Applied);
        var b = _prefs.Set(u, f, null, "flat", readB, DateTime.UtcNow);
        Assert.False(b.Applied);
        Assert.Equal("chronological", b.Current.Mode);
        Assert.Equal("chronological", _prefs.Get(u, f)!.Mode);
    }

    [Fact]
    public void AnUnchangedWriteKeepsTheRevisionAndAStaleOneIsStillRefused()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        var one = _prefs.Set(u, f, null, "manual", 0, DateTime.UtcNow);
        var same = _prefs.Set(u, f, null, "manual", one.Current.Rev, DateTime.UtcNow);
        Assert.True(same.Applied);
        Assert.Equal(one.Current.Rev, same.Current.Rev);                       // nothing changed, so nothing new to be stale about
        Assert.True(_prefs.Set(u, f, null, "flat", same.Current.Rev, DateTime.UtcNow).Applied);   // the next write based on it is accepted
        var stale = _prefs.Set(u, f, null, "flat", 0, DateTime.UtcNow);       // a device still on revision 0 writes the value that is stored: refused, and told the revision
        Assert.False(stale.Applied);
        Assert.Equal(2, stale.Current.Rev);
    }

    [Fact]
    public void AResetIsBasedOnARevisionKeepsTheRevisionAndAWriteDelayedPastItCannotBringTheChoiceBack()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        var chosen = _prefs.Set(u, f, null, "manual", 0, DateTime.UtcNow);          // revision 1
        Assert.False(_prefs.Clear(u, f, 0, DateTime.UtcNow).Applied);                // a reset based on an old read is refused
        Assert.Equal("manual", _prefs.Get(u, f)!.Mode);
        var reset = _prefs.Clear(u, f, chosen.Current.Rev, DateTime.UtcNow);         // revision 2, an empty entry
        Assert.True(reset.Applied);
        Assert.Null(_prefs.Get(u, f));
        var delayed = _prefs.Set(u, f, null, "chronological", chosen.Current.Rev, DateTime.UtcNow);   // sent before the reset, arrives after it
        Assert.False(delayed.Applied);
        Assert.Null(_prefs.Get(u, f));
        var path = Path.Combine(_w.Root, "preferences", u.ToString("N") + ".json");
        Assert.Contains("\"rev\": 2", File.ReadAllText(path));                      // the empty entry is what keeps the revision across a restart
        var restarted = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance);
        Assert.False(restarted.Set(u, f, null, "chronological", 1, DateTime.UtcNow).Applied);
        Assert.True(restarted.Set(u, f, null, "chronological", 2, DateTime.UtcNow).Applied);
    }

    [Fact]
    public void EmptyEntriesLeftByResetsAreTheFirstToGoBeyondTheLimit()
    {
        var u = Guid.NewGuid();
        var kept = Guid.NewGuid();
        Put(u, kept, null, "flat");
        var resets = Enumerable.Range(0, UserPreferenceStore.MaxPerUser).Select(_ => Guid.NewGuid()).ToList();
        foreach (var r in resets) { Put(u, r, null, "flat"); _prefs.Clear(u, r, 1, DateTime.UtcNow); }
        Assert.Equal("flat", _prefs.Get(u, kept)!.Mode);   // a real choice is not dropped to make room for the memory of a reset
        var file = File.ReadAllText(Path.Combine(_w.Root, "preferences", u.ToString("N") + ".json"));
        Assert.True(file.Split("\"updated\"").Length - 1 <= UserPreferenceStore.MaxPerUser);
    }

    [Fact]
    public void AFileWrittenBeforeRevisionsLoadsUnchangedAndTheFirstWriteBasedOnRevisionZeroIsAccepted()
    {
        var (u, f, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(_w.Root, "preferences"));
        var path = Path.Combine(_w.Root, "preferences", u.ToString("N") + ".json");
        File.WriteAllText(path, $"{{\"schemaVersion\": 1, \"franchises\": {{\"{f:N}\": {{\"viewId\": \"{v}\", \"mode\": \"manual\", \"updated\": \"2026-12-05T10:00:00Z\", \"seq\": 1790000000000}}}}}}");
        var read = _prefs.State(u, f);
        Assert.Equal((v, "manual", 0L), (read.ViewId, read.Mode, read.Rev));       // the old file is understood as it is; its device-clock sequence number is ignored
        var next = _prefs.Set(u, f, null, "chronological", read.Rev, DateTime.UtcNow);
        Assert.True(next.Applied);
        Assert.Equal((v, "chronological", 1L), (next.Current.ViewId, next.Current.Mode, next.Current.Rev));
        Assert.DoesNotContain("seq", File.ReadAllText(path));
    }

    [Fact]
    public async Task TheEndpointAnswers409WithTheCurrentStateForAStaleWriteOrResetAndRequiresTheRevision()
    {
        var show = MakeSeries("Show", "1", (1, 1));
        var f = await _w.Create("F", show);
        _w.Users.Visible.Add(show.Id);
        var user = Guid.NewGuid();
        var controller = new PreferencesController(_prefs, _w.Browser) { ControllerContext = ContextFor(user) };
        var order = f.Document.Views[0].Id;

        Assert.Equal(FranchiseError.PreconditionRequired, (await Assert.ThrowsAsync<FranchiseException>(() => controller.Put(f.Document.Id, new PreferenceRequest(order, "manual")))).Error);
        Assert.Equal(FranchiseError.PreconditionRequired, (await Assert.ThrowsAsync<FranchiseException>(() => controller.Delete(f.Document.Id))).Error);

        Assert.Equal(1, (await controller.Put(f.Document.Id, new PreferenceRequest(null, "manual", 0))).Value!.Rev);
        var stale = await controller.Put(f.Document.Id, new PreferenceRequest(null, "flat", 0));
        var conflict = Assert.IsType<ConflictObjectResult>(stale.Result);
        var current = Assert.IsType<PreferenceDto>(conflict.Value);
        Assert.Equal(("manual", 1L), (current.Mode, current.Rev));
        var staleReset = Assert.IsType<ConflictObjectResult>((await controller.Delete(f.Document.Id, 0)).Result);
        Assert.Equal("manual", Assert.IsType<PreferenceDto>(staleReset.Value).Mode);
        Assert.Equal("manual", _prefs.Get(user, f.Document.Id)!.Mode);

        var reset = (await controller.Delete(f.Document.Id, 1)).Value!;
        Assert.Equal((null, 2L), (reset.Mode, reset.Rev));
        Assert.Equal(2, (await controller.Get(f.Document.Id)).Value!.Rev);
    }

    [Fact]
    public async Task PreferencesAreNotInTheExportAndTheStoreScanIgnoresTheirFolder()
    {
        var f = await _w.Create("F", MakeSeries("Show", "1", (1, 1)));
        Put(Guid.NewGuid(), f.Document.Id, f.Document.Views[0].Id, "manual");
        var export = await new BackupService(_w.Store, _w.Settings).ExportAsync();
        Assert.DoesNotContain("preferences", export, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"mode\"", export);
        var (all, unreadable) = await _w.Store.ScanAsync();   // what an older version reads: franchises/ only
        Assert.Single(all);
        Assert.Empty(unreadable);
    }

    // ---- request size (L2)

    private static async Task<(ObjectResult? Result, bool Passed, string Body)> Guard(long limit, Func<DefaultHttpContext, Task>? setup = null, long? declared = null, byte[]? body = null)
    {
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(body ?? []);
        http.Request.ContentLength = declared;
        if (setup is not null) { await setup(http); }
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var executing = new ResourceExecutingContext(action, new List<IFilterMetadata>(), new List<IValueProviderFactory>());
        var passed = false;
        var text = string.Empty;
        await new BodySizeGuardAttribute(limit).OnResourceExecutionAsync(executing, () =>
        {
            passed = true;
            text = new StreamReader(http.Request.Body).ReadToEnd();
            return Task.FromResult(new ResourceExecutedContext(action, new List<IFilterMetadata>()));
        });
        return (executing.Result as ObjectResult, passed, text);
    }

    [Fact]
    public async Task ABodyOverTheLimitIsAnswered413WhetherItsSizeWasDeclaredOrNotAndAnythingWithinItPassesUnchanged()
    {
        var over = new byte[2048];
        var declared = await Guard(1024, declared: 2048, body: over);
        Assert.Equal(413, declared.Result?.StatusCode);
        Assert.False(declared.Passed);                                              // refused before anything was read

        var chunked = await Guard(1024, declared: null, body: over);               // no declared size (chunked): read here, up to the limit
        Assert.Equal(413, chunked.Result?.StatusCode);
        Assert.False(chunked.Passed);

        var exactly = await Guard(1024, declared: null, body: new byte[1024]);
        Assert.Null(exactly.Result);                                                // exactly the limit is allowed
        Assert.True(exactly.Passed);

        var small = await Guard(1024, declared: null, body: "{\"a\":1}"u8.ToArray());
        Assert.True(small.Passed);
        Assert.Equal("{\"a\":1}", small.Body);                                      // handed on intact, from the start

        var declaredSmall = await Guard(1024, declared: 7, body: "{\"a\":1}"u8.ToArray());
        Assert.True(declaredSmall.Passed);
        Assert.Equal("{\"a\":1}", declaredSmall.Body);
    }

    // ---- access

    [Fact]
    public void DraftEndpointsAreAdministratorOnlyAndPreferencesAreSignedInOnly()
    {
        Assert.Contains(typeof(AdminDraftController).GetCustomAttributes(true).OfType<AuthorizeAttribute>(), x => x.Policy == Policies.RequiresElevation);
        var prefs = typeof(PreferencesController).GetCustomAttributes(true).OfType<AuthorizeAttribute>().Single();
        Assert.Null(prefs.Policy);
        Assert.All(typeof(PreferencesController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly), m => Assert.Empty(m.GetCustomAttributes().OfType<IAllowAnonymous>()));
    }

    [Fact]
    public void ATooBusyPreviewMapsTo429()
        => Assert.Equal(429, FranchiseExceptionFilterAttribute.StatusFor(FranchiseError.Busy));

    private static ControllerContext ContextFor(Guid? user) => new()
    {
        HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(user is { } id ? [new System.Security.Claims.Claim(ApiRequest.UserIdClaim, id.ToString())] : [], "test"))
        }
    };
}
