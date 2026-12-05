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

    [Fact]
    public void PreferencesAreKeptPerUserAndPerFranchiseAndPartialSavesKeepTheOtherField()
    {
        var (a, b, f1, f2, v1, v2) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var now = DateTime.UtcNow;
        _prefs.Set(a, f1, v1, null, now);
        _prefs.Set(a, f1, null, "chronological", now);
        _prefs.Set(a, f2, v2, "grouped", now);
        _prefs.Set(b, f1, v2, "flat", now);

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
        _prefs.Set(u, f, v, "flat", DateTime.UtcNow);
        var path = Path.Combine(_w.Root, "preferences", u.ToString("N") + ".json");
        File.SetLastWriteTimeUtc(path, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        _prefs.Set(u, f, v, "flat", DateTime.UtcNow);
        Assert.Equal(new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void ABadModeOrAnEmptyViewIdIsRefusedAndClearForgets()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Throws<FranchiseException>(() => _prefs.Set(u, f, null, "sideways", DateTime.UtcNow));
        Assert.Throws<FranchiseException>(() => _prefs.Set(u, f, Guid.Empty, null, DateTime.UtcNow));
        _prefs.Set(u, f, null, "manual", DateTime.UtcNow);
        Assert.True(_prefs.Clear(u, f));
        Assert.False(_prefs.Clear(u, f));
        Assert.Null(_prefs.Get(u, f));
    }

    [Fact]
    public void ADeletedFranchiseTakesEveryUsersChoiceWithItAndLeavesOthers()
    {
        var (a, b, gone, kept) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        foreach (var user in new[] { a, b }) { _prefs.Set(user, gone, null, "flat", DateTime.UtcNow); _prefs.Set(user, kept, null, "grouped", DateTime.UtcNow); }
        _prefs.ForgetFranchise(gone);
        Assert.All(new[] { a, b }, user => { Assert.Null(_prefs.Get(user, gone)); Assert.Equal("grouped", _prefs.Get(user, kept)!.Mode); });
    }

    [Fact]
    public void FilesOfUsersThatNoLongerExistArePruned()
    {
        var (here, away) = (Guid.NewGuid(), Guid.NewGuid());
        _prefs.Set(here, Guid.NewGuid(), null, "flat", DateTime.UtcNow);
        _prefs.Set(away, Guid.NewGuid(), null, "flat", DateTime.UtcNow);
        Assert.Equal(1, _prefs.PruneUsers(u => u == here));
        Assert.False(File.Exists(Path.Combine(_w.Root, "preferences", away.ToString("N") + ".json")));
        Assert.True(File.Exists(Path.Combine(_w.Root, "preferences", here.ToString("N") + ".json")));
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
        Assert.Equal(FranchiseError.Conflict, Assert.Throws<FranchiseException>(() => _prefs.Set(u, f, null, "flat", DateTime.UtcNow)).Error);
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
        Assert.Throws<FranchiseException>(() => _prefs.Set(u, f, null, "flat", DateTime.UtcNow));
        Assert.Contains("99", File.ReadAllText(path));
    }

    [Fact]
    public async Task SavingAPreferenceNeverChangesTheFranchiseDocumentOrItsETag()
    {
        var f = await _w.Create("F", MakeSeries("Show", "1", (1, 1)));
        var before = File.ReadAllBytes(_w.MainFile(f.Document.Id));
        _prefs.Set(Guid.NewGuid(), f.Document.Id, f.Document.Views[0].Id, "manual", DateTime.UtcNow);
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

        var saved = (await controller.Put(f.Document.Id, new PreferenceRequest(order, "chronological"))).Value!;
        Assert.Equal((order, "chronological", false), (saved.ViewId, saved.Mode, saved.Stale));
        Assert.Equal("chronological", _prefs.Get(user, f.Document.Id)!.Mode);
        Assert.Null(_prefs.Get(Guid.NewGuid(), f.Document.Id));   // another user sees nothing

        await Assert.ThrowsAsync<FranchiseException>(() => controller.Put(f.Document.Id, new PreferenceRequest(Guid.NewGuid(), null)));
        await Assert.ThrowsAsync<FranchiseException>(() => controller.Put(f.Document.Id, new PreferenceRequest(null, null)));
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
        await controller.Put(f.Document.Id, new PreferenceRequest(second, "manual"));
        await _w.Store.UpdateAsync(f.Document.Id, withTwo.ETag, d => _w.Views.DeleteView(d, second));

        var got = (await controller.Get(f.Document.Id)).Value!;

        Assert.Null(got.ViewId);
        Assert.True(got.Stale);
        Assert.Equal("manual", got.Mode);   // the mode survives; only the missing order is dropped
    }

    [Fact]
    public void AnOlderChoiceArrivingAfterANewerOneDoesNotReplaceIt()
    {
        var (u, f, v1, v2) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _prefs.Set(u, f, v2, "manual", DateTime.UtcNow, 2000);
        var late = _prefs.Set(u, f, v1, "flat", DateTime.UtcNow, 1000);
        Assert.Equal((v2, "manual"), (late.ViewId, late.Mode));
        Assert.Equal((v2, "manual"), (_prefs.Get(u, f)!.ViewId, _prefs.Get(u, f)!.Mode));
        Assert.Equal(v1, _prefs.Set(u, f, v1, null, DateTime.UtcNow, 3000).ViewId);   // a newer one does
    }

    [Fact]
    public async Task PreferencesAreNotInTheExportAndTheStoreScanIgnoresTheirFolder()
    {
        var f = await _w.Create("F", MakeSeries("Show", "1", (1, 1)));
        _prefs.Set(Guid.NewGuid(), f.Document.Id, f.Document.Views[0].Id, "manual", DateTime.UtcNow);
        var export = await new BackupService(_w.Store, _w.Settings).ExportAsync();
        Assert.DoesNotContain("preferences", export, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"mode\"", export);
        var (all, unreadable) = await _w.Store.ScanAsync();   // what an older version reads: franchises/ only
        Assert.Single(all);
        Assert.Empty(unreadable);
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
