using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Hiding;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.1 review remediation (H1, M1-M4 and the localized findings). Written without a compiler run; see HANDOFF.</summary>
public sealed class Phase91Tests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private string SettingsFile => Path.Combine(_w.Root, "settings.json");

    private FranchiseSettings NewSettings() => new(_w.Root, NullLogger<FranchiseSettings>.Instance);

    private AdminController Admin(FranchiseSettings? settings = null) => new(_w.Store, _w.Resolver, _w.Editor, _w.Projector, _w.Users, new AdminDescriber(_w.Resolver), settings ?? _w.Settings)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ApiRequest.UserIdClaim, Guid.NewGuid().ToString("N"))], "test")) } }
    };

    private LibraryEntries Entries() => new(_w.Store, _w.Settings, _w.Resolver, _w.Users, NullLogger<LibraryEntries>.Instance);

    private async Task<(StoredFranchise F, Library.MediaItem A, Library.MediaItem B, Guid Box)> Franchise()
    {
        var a = _w.Series("Alpha", Guid.NewGuid().ToString("N"));
        var b = _w.Series("Bravo", Guid.NewGuid().ToString("N"));
        var f = await _w.Create("Saga", a, b);
        var box = Guid.NewGuid();
        f = await _w.Store.SetCollectionIdAsync(f.Document.Id, box);
        _w.Users.Visible.UnionWith([a.Id, b.Id, box]);
        return (f, a, b, box);
    }

    // ---- H1: unreadable settings are never destroyed

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"hideOriginals\":\"not a list\"}")]
    public void UnreadableSettingsAreKeptRefuseWritesAndFailOpen(string text)
    {
        File.WriteAllText(SettingsFile, text);
        var s = NewSettings();
        var id = Guid.NewGuid();
        Assert.NotNull(s.Problem);
        Assert.Contains("Recheck", s.Problem);
        Assert.False(s.HidesOriginals(id)); // fail open: nothing hidden, cards shown
        Assert.True(s.ShowsInLibrary(id));
        Assert.Equal(FranchiseError.Conflict, Assert.Throws<FranchiseException>(() => s.SetHideOriginals(id, true)).Error);
        Assert.Throws<FranchiseException>(() => s.SetDescription(id, "x"));
        Assert.Throws<FranchiseException>(() => s.SetSortName(id, "x"));
        Assert.Throws<FranchiseException>(() => s.SetArtwork(id, new FranchiseArtwork(Guid.NewGuid(), null)));
        Assert.Throws<FranchiseException>(() => s.Apply(id, new PresentationChange(Description: "x"), null));
        Assert.Throws<FranchiseException>(() => s.Forget(id));
        Assert.Equal(text, File.ReadAllText(SettingsFile)); // the original is untouched
        Assert.Contains(Directory.GetFiles(_w.Root), f => Path.GetFileName(f).StartsWith("settings.json.unreadable-", StringComparison.Ordinal)); // and a copy was kept
    }

    [Fact]
    public void AMissingSettingsFileIsNormalAndWritable()
    {
        var s = NewSettings();
        Assert.Null(s.Problem);
        s.SetHideOriginals(Guid.NewGuid(), true);
        Assert.True(File.Exists(SettingsFile));
    }

    [Fact]
    public void RecheckPicksUpARepairedFileWithoutTouchingTheDisk()
    {
        File.WriteAllText(SettingsFile, "{ broken");
        var s = NewSettings();
        Assert.NotNull(s.Problem);
        var id = Guid.NewGuid();
        File.WriteAllText(SettingsFile, $"{{\"hideOriginals\":[\"{id}\"],\"notInLibrary\":[]}}");
        Assert.NotNull(s.Problem); // not re-read until asked
        Assert.Null(s.Recheck());
        Assert.True(s.HidesOriginals(id));
        s.SetShowInLibrary(id, false); // writable again
    }

    [Fact]
    public void AnAdministrativeOperationCannotDestroyUnreadableSettingsViaTheController()
    {
        File.WriteAllText(SettingsFile, "{ broken");
        var s = NewSettings();
        var controller = Admin(s);
        Assert.NotNull(controller.RecheckSettings().Value!.Problem);
        Assert.Equal("{ broken", File.ReadAllText(SettingsFile));
        Assert.NotNull(new FranchiseOrganizerController(s).GetHealth().Value!.SettingsProblem);
    }

    // ---- M1: atomic presentation saves

    [Fact]
    public void AnInvalidPresentationRequestChangesNothingAndWritesNothing()
    {
        var s = NewSettings();
        var id = Guid.NewGuid();
        s.Apply(id, new PresentationChange(true, true, "Kept", "Alpha Sort"), null);
        var before = File.ReadAllText(SettingsFile);
        var generation = s.Generation;
        Assert.Throws<FranchiseException>(() => s.Apply(id, new PresentationChange(false, false, "New description", new string('x', FranchiseSettings.MaxSortName + 1)), null));
        Assert.Throws<FranchiseException>(() => s.Apply(id, new PresentationChange(false, false, "New description", "line\nbreak"), null));
        Assert.Throws<FranchiseException>(() => s.Apply(id, new PresentationChange(false, false, new string('d', FranchiseSettings.MaxDescription + 1)), null));
        Assert.Equal(before, File.ReadAllText(SettingsFile));
        Assert.Equal(generation, s.Generation);
        Assert.True(s.HidesOriginals(id));
        Assert.Equal("Kept", s.DescriptionOf(id));
        Assert.Equal("Alpha Sort", s.SortNameOf(id));
    }

    [Fact]
    public void AValidPresentationRequestIsOneWriteAndKeepsOtherFranchises()
    {
        var s = NewSettings();
        var other = Guid.NewGuid();
        var id = Guid.NewGuid();
        s.Apply(other, new PresentationChange(true, true, "Other", "Other Sort"), null);
        var generation = s.Generation;
        s.Apply(id, new PresentationChange(false, true, "Mine", "Mine Sort", [new Library.DisplayLibrary(Guid.NewGuid())], new FranchiseArtwork(Guid.NewGuid(), null)), null);
        Assert.Equal(generation + 1, s.Generation); // one save for six fields
        var again = NewSettings();
        Assert.Equal("Mine", again.DescriptionOf(id));
        Assert.Equal("Other", again.DescriptionOf(other));
        Assert.Equal("Other Sort", again.SortNameOf(other));
        Assert.True(again.HidesOriginals(other));
    }

    [Fact]
    public void APersistenceFailureLeavesMemoryAndDiskAsTheyWere()
    {
        Directory.CreateDirectory(SettingsFile); // a directory where the file belongs: replacing it fails
        var s = NewSettings();
        var id = Guid.NewGuid();
        var generation = s.Generation;
        Assert.ThrowsAny<Exception>(() => s.SetHideOriginals(id, true));
        Assert.ThrowsAny<Exception>(() => s.Apply(id, new PresentationChange(true, true, "x"), null));
        Assert.False(s.HidesOriginals(id)); // memory was not changed ahead of the disk
        Assert.Null(s.DescriptionOf(id));
        Assert.Equal(generation, s.Generation);
        Directory.Delete(SettingsFile);
        s.SetHideOriginals(id, true); // and it works once the disk does
        Assert.True(NewSettings().HidesOriginals(id));
    }

    // ---- M2: concurrent administration sessions

    [Fact]
    public void TwoSessionsCannotSilentlyOverwriteEachOther()
    {
        var s = NewSettings();
        var id = Guid.NewGuid();
        var opened = s.VersionOf(id); // both sessions read this
        var first = s.Apply(id, new PresentationChange(Description: "First wins"), opened);
        Assert.NotEqual(opened, first);
        var refusal = Assert.Throws<FranchiseException>(() => s.Apply(id, new PresentationChange(Description: "Second loses", SortName: "S"), opened));
        Assert.Equal(FranchiseError.PreconditionFailed, refusal.Error);
        Assert.Equal("First wins", s.DescriptionOf(id));
        Assert.Null(s.SortNameOf(id));
        s.Apply(id, new PresentationChange(Description: "Second, after reloading"), first); // the reloaded version goes through
        Assert.Equal("Second, after reloading", s.DescriptionOf(id));
    }

    [Fact]
    public void TheVersionChangesWithAnyPresentationSettingAndNotWithAnotherFranchise()
    {
        var s = NewSettings();
        var id = Guid.NewGuid();
        var v0 = s.VersionOf(id);
        s.SetHideOriginals(Guid.NewGuid(), true);
        Assert.Equal(v0, s.VersionOf(id));
        s.SetSortName(id, "A");
        var v1 = s.VersionOf(id);
        s.SetArtwork(id, new FranchiseArtwork(Guid.NewGuid(), null));
        Assert.NotEqual(v1, s.VersionOf(id));
        Assert.NotEqual(v0, v1);
    }

    [Fact]
    public async Task TheControllerReturnsThe412ForAStaleVersionAndNothingChanges()
    {
        var (f, _, _, _) = await Franchise();
        var controller = Admin();
        var read = (await controller.Presentation(f.Document.Id)).Value!;
        Assert.Equal(read.Version, controller.Response.Headers.ETag.ToString());
        await controller.SetPresentation(f.Document.Id, read with { Description = "From session one" }, read.Version);
        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => controller.SetPresentation(f.Document.Id, read with { Description = "From session two" }, read.Version));
        Assert.Equal(FranchiseError.PreconditionFailed, refusal.Error);
        Assert.Equal(412, FranchiseExceptionFilterAttribute.StatusFor(refusal.Error));
        Assert.Equal("From session one", _w.Settings.DescriptionOf(f.Document.Id));
    }

    // ---- M3: forward compatibility

    [Fact]
    public void UnknownFieldsFromAFutureVersionSurviveSaves()
    {
        var id = Guid.NewGuid();
        File.WriteAllText(SettingsFile, $"{{\"hideOriginals\":[\"{id}\"],\"notInLibrary\":[],\"futureThing\":{{\"a\":[1,2,3]}},\"theme\":\"dark\"}}");
        var s = NewSettings();
        s.SetShowInLibrary(id, false);
        s.SetSortName(id, "Zeta");
        using var doc = JsonDocument.Parse(File.ReadAllText(SettingsFile));
        Assert.Equal("dark", doc.RootElement.GetProperty("theme").GetString());
        Assert.Equal(3, doc.RootElement.GetProperty("futureThing").GetProperty("a").GetArrayLength());
        Assert.True(doc.RootElement.TryGetProperty("sortNames", out _));
        Assert.True(NewSettings().HidesOriginals(id)); // the legacy fields are intact
    }

    // ---- M4: artwork by stable source

    [Fact]
    public async Task ArtworkIsStoredAsTheSourceAndRejectsItemsOutsideTheFranchise()
    {
        var (f, a, b, _) = await Franchise();
        var outsider = _w.Series("Outsider", Guid.NewGuid().ToString("N"));
        var controller = Admin();
        var read = (await controller.Presentation(f.Document.Id)).Value!;
        var ok = await controller.SetPresentation(f.Document.Id, read with { ArtworkChosen = true, PosterItemId = b.Id, Description = "kept" }, read.Version);
        Assert.Equal(b.Id, ok.Value!.PosterItemId);
        var stored = _w.Settings.ArtworkOf(f.Document.Id);
        Assert.Equal(f.Document.Sources.Single(x => x.Ref.ProviderIds.Values.Contains(b.ProviderIds.Values.First())).Id, stored.PosterSourceId);
        Assert.NotEqual(b.Id, stored.PosterSourceId); // a source id, not an item id

        var again = (await controller.Presentation(f.Document.Id)).Value!;
        var bad = await controller.SetPresentation(f.Document.Id, again with { ArtworkChosen = true, PosterItemId = outsider.Id, Description = "must not be saved", SortName = "nor this" }, again.Version);
        Assert.IsType<BadRequestObjectResult>(bad.Result);
        Assert.Equal("kept", _w.Settings.DescriptionOf(f.Document.Id)); // an invalid request changed nothing at all
        Assert.Null(_w.Settings.SortNameOf(f.Document.Id));
        Assert.Equal(stored, _w.Settings.ArtworkOf(f.Document.Id));
        Assert.NotEqual(a.Id, Guid.Empty);
    }

    [Fact]
    public async Task ArtworkUsesTheChosenMemberOnlyWhenTheUserCanSeeItAndOtherwiseFallsBack()
    {
        var (f, a, b, box) = await Franchise();
        _w.Users.WithImage.UnionWith([a.Id, b.Id, box]);
        _w.Users.WithBackdrop.UnionWith([a.Id, b.Id]);
        var sourceOfB = f.Document.Sources.Single(x => x.Ref.ProviderIds.Values.Contains(b.ProviderIds.Values.First())).Id;
        _w.Settings.SetArtwork(f.Document.Id, new FranchiseArtwork(sourceOfB, sourceOfB));
        var entries = Entries();
        Assert.Equal(b.Id, (await entries.ForUserAsync(User)).Franchises.Single().ImageItemId);
        var info = await entries.PageInfoAsync(User, f.Document.Id);
        Assert.Equal(b.Id, info!.PosterItemId);
        Assert.Equal(b.Id, info.BackdropItemId);

        // The member is hidden from this user: no leak, automatic artwork (the collection).
        _w.Users.Visible.Remove(b.Id);
        _w.Users.LibraryChanges++;
        Assert.Equal(box, (await entries.ForUserAsync(User)).Franchises.Single().ImageItemId);
        Assert.NotEqual(b.Id, (await entries.PageInfoAsync(User, f.Document.Id))!.PosterItemId);

        // A source that is not part of the franchise (removed, or never was) falls back too.
        _w.Users.Visible.Add(b.Id);
        _w.Settings.SetArtwork(f.Document.Id, new FranchiseArtwork(Guid.NewGuid(), Guid.NewGuid()));
        _w.Users.LibraryChanges++;
        Assert.Equal(box, (await entries.ForUserAsync(User)).Franchises.Single().ImageItemId);
        Assert.Equal(box, (await entries.PageInfoAsync(User, f.Document.Id))!.PosterItemId);
    }

    [Fact]
    public async Task AnArtworkChoiceWhoseSourceNoLongerResolvesIsReportedAndFallsBack()
    {
        var (f, _, _, _) = await Franchise();
        _w.Settings.SetArtwork(f.Document.Id, new FranchiseArtwork(Guid.NewGuid(), null));
        var read = (await Admin().Presentation(f.Document.Id)).Value!;
        Assert.Null(read.PosterItemId);
        Assert.Contains("poster", read.Warning);
    }

    // ---- localized findings

    [Fact]
    public async Task TheCustomSortNameIsCarriedToTheLibraryEntryAndControlCharactersAreRefused()
    {
        var (f, _, _, _) = await Franchise();
        _w.Settings.SetSortName(f.Document.Id, "  The Zeta Saga ");
        Assert.Equal("The Zeta Saga", (await Entries().ForUserAsync(User)).Franchises.Single().SortName);
        Assert.Throws<FranchiseException>(() => _w.Settings.SetSortName(f.Document.Id, "bad\tname"));
        Assert.Throws<FranchiseException>(() => _w.Settings.SetSortName(f.Document.Id, "bad\u0007name"));
    }

    [Fact]
    public async Task DeletingAFranchiseRemovesItsSettingsAndOnlyItsSettings()
    {
        var (f, _, _, _) = await Franchise();
        var keep = Guid.NewGuid();
        _w.Settings.Apply(f.Document.Id, new PresentationChange(false, true, "Gone", "Gone Sort", null, new FranchiseArtwork(Guid.NewGuid(), null)), null);
        _w.Settings.Apply(keep, new PresentationChange(true, true, "Stays", "Stays Sort"), null);
        await Admin().Delete(f.Document.Id, false, f.ETag);
        Assert.Null(_w.Settings.DescriptionOf(f.Document.Id));
        Assert.Null(_w.Settings.SortNameOf(f.Document.Id));
        Assert.Equal(new FranchiseArtwork(null, null), _w.Settings.ArtworkOf(f.Document.Id));
        Assert.False(_w.Settings.HidesOriginals(f.Document.Id));
        Assert.Equal("Stays", _w.Settings.DescriptionOf(keep));
        Assert.True(_w.Settings.HidesOriginals(keep));
    }

    [Fact]
    public async Task TheSummariesCountEachSourceKindAndUseTheChosenPosterAsTheThumbnail()
    {
        var (f, a, b, _) = await Franchise();
        _w.Users.WithImage.UnionWith([a.Id, b.Id]);
        var sourceOfB = f.Document.Sources.Single(x => x.Ref.ProviderIds.Values.Contains(b.ProviderIds.Values.First())).Id;
        _w.Settings.SetArtwork(f.Document.Id, new FranchiseArtwork(sourceOfB, null));
        var summary = Assert.Single((await Admin().Summaries()).Value!);
        Assert.Equal(f.Document.Id, summary.Id);
        Assert.Equal((2, 2, 0, 0, "ok"), (summary.Sources, summary.Series, summary.Movies, summary.Episodes, summary.Status));
        Assert.Equal(f.ETag, summary.ETag);
        Assert.Equal(b.Id, summary.ImageItemId);
    }
}
