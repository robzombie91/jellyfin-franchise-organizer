using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>1.0.0.5: the settings new franchises start with, and applying them to existing franchises.</summary>
public sealed class NewFranchiseDefaultsTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private AdminSettingsController Controller() => new(_w.Settings, _w.Users, _w.Store)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };

    private async Task<Guid> NewFranchise(string name = "Saga")
    {
        var f = await _w.Create(name, _w.Series(name + " One", Guid.NewGuid().ToString("N")));
        _w.Settings.ApplyNewFranchiseDefaults(f.Document.Id);
        return f.Document.Id;
    }

    [Fact]
    public async Task WithoutChosenDefaultsANewFranchiseGetsTheBuiltInOnes()
    {
        var id = await NewFranchise();
        Assert.False(_w.Settings.HasCustomDefaults);
        Assert.True(_w.Settings.ShowsInLibrary(id));
        Assert.False(_w.Settings.HidesOriginals(id));
        Assert.Equal("seasons", _w.Settings.InlineViewerOf(id));
        Assert.Empty(_w.Settings.ModesOf(id).Hidden);
    }

    [Fact]
    public async Task ChosenDefaultsAreGivenToNewFranchisesAndSurviveARestart()
    {
        _w.Settings.SetDefaults(new NewFranchiseDefaults(true, true, null, ["chronological"], "manual", "disabled", true), null);
        var id = await NewFranchise();
        Assert.True(_w.Settings.HidesOriginals(id));
        Assert.Equal(["chronological"], _w.Settings.ModesOf(id).Hidden);
        Assert.Equal("manual", _w.Settings.ModesOf(id).Default);
        Assert.Equal("disabled", _w.Settings.InlineViewerOf(id));

        var again = new FranchiseSettings(_w.Root, NullLogger<FranchiseSettings>.Instance);
        Assert.True(again.HasCustomDefaults);
        Assert.True(again.Defaults().MatchCollection);
        Assert.Equal(_w.Settings.DefaultsVersion(), again.DefaultsVersion());
    }

    [Fact]
    public void HidingTheOriginalsNeedsTheCardShown()
    {
        _w.Settings.SetDefaults(new NewFranchiseDefaults(ShowInLibrary: false, HideOriginals: true), null);
        Assert.False(_w.Settings.Defaults().HideOriginals);
    }

    [Theory]
    [InlineData(new[] { "flat", "grouped", "manual", "chronological" }, null, null)]
    [InlineData(new[] { "manual" }, "manual", null)]
    [InlineData(new string[0], "sideways", null)]
    [InlineData(new string[0], null, "everywhere")]
    public void InvalidDefaultsAreRefusedAndChangeNothing(string[] hidden, string? mode, string? viewer)
    {
        var before = _w.Settings.DefaultsVersion();
        var ex = Assert.Throws<FranchiseException>(() => _w.Settings.SetDefaults(new NewFranchiseDefaults(HiddenModes: hidden, DefaultMode: mode, InlineViewer: viewer ?? "seasons"), null));
        Assert.Equal(FranchiseError.Invalid, ex.Error);
        Assert.Equal(before, _w.Settings.DefaultsVersion());
        Assert.False(_w.Settings.HasCustomDefaults);
    }

    [Fact]
    public void AStaleVersionIsRefused()
    {
        var first = _w.Settings.DefaultsVersion();
        _w.Settings.SetDefaults(new NewFranchiseDefaults(HideOriginals: true), first);
        var ex = Assert.Throws<FranchiseException>(() => _w.Settings.SetDefaults(new NewFranchiseDefaults(), first));
        Assert.Equal(FranchiseError.PreconditionFailed, ex.Error);
        Assert.True(_w.Settings.Defaults().HideOriginals);
    }

    [Fact]
    public void ResettingRestoresTheBuiltInDefaults()
    {
        _w.Settings.SetDefaults(new NewFranchiseDefaults(HideOriginals: true), null);
        _w.Settings.SetDefaults(null, _w.Settings.DefaultsVersion());
        Assert.False(_w.Settings.HasCustomDefaults);
        Assert.Equal(NewFranchiseDefaults.BuiltIn.InlineViewer, _w.Settings.Defaults().InlineViewer);
    }

    [Fact]
    public async Task ApplyingToExistingFranchisesPreviewsFirstAndChangesOnlyTheChosenParts()
    {
        var a = await NewFranchise("Alpha");
        var b = await NewFranchise("Beta");
        _w.Settings.Apply(a, new PresentationChange(Description: "Mine", InlineViewer: "all"), null);
        _w.Settings.SetDefaults(new NewFranchiseDefaults(HideOriginals: true, InlineViewer: "seasons"), null);

        var preview = (await Controller().ApplyDefaults(new ApplyDefaultsRequest(["card", "viewer"], Preview: true))).Value!;
        Assert.False(preview.Applied);
        Assert.Equal(["Alpha", "Beta"], preview.Franchises.Select(f => f.Name));
        Assert.Equal(["card", "viewer"], preview.Franchises[0].Fields);
        Assert.Equal(["card"], preview.Franchises[1].Fields);
        Assert.False(_w.Settings.HidesOriginals(a)); // a preview changes nothing

        var applied = (await Controller().ApplyDefaults(new ApplyDefaultsRequest(["card", "viewer"], Preview: false))).Value!;
        Assert.True(applied.Applied);
        Assert.Empty(applied.Failed);
        Assert.True(_w.Settings.HidesOriginals(a) && _w.Settings.HidesOriginals(b));
        Assert.Equal("seasons", _w.Settings.InlineViewerOf(a));
        Assert.Equal("Mine", _w.Settings.DescriptionOf(a)); // never touched

        var nothing = (await Controller().ApplyDefaults(new ApplyDefaultsRequest(["card", "viewer"], Preview: true))).Value!;
        Assert.Empty(nothing.Franchises);
    }

    [Fact]
    public async Task ApplyingNeedsAKnownPart()
    {
        Assert.IsType<BadRequestObjectResult>((await Controller().ApplyDefaults(new ApplyDefaultsRequest([], false))).Result);
        Assert.IsType<BadRequestObjectResult>((await Controller().ApplyDefaults(new ApplyDefaultsRequest(["artwork"], false))).Result);
    }

    [Fact]
    public void TheControllerTakesLibraryIdsAndRefusesUnknownOnes()
    {
        var library = _w.Users.AllLibraries()[0].Id;
        var saved = Controller().SetDefaults(new DefaultsSetting(DisplayLibraryIds: [library], InlineViewer: "all")).Value!;
        Assert.Equal([library], saved.Defaults.DisplayLibraryIds!);
        Assert.Equal("all", saved.Defaults.InlineViewer);
        Assert.True(saved.CustomDefaults);
        Assert.IsType<BadRequestObjectResult>(Controller().SetDefaults(new DefaultsSetting(DisplayLibraryIds: [Guid.NewGuid()])).Result);
    }

    [Fact]
    public void TheSyncDelayMustBeInRange()
    {
        Assert.IsType<BadRequestObjectResult>(Controller().SetSync(new SyncSetting(0)).Result);
        Assert.IsType<BadRequestObjectResult>(Controller().SetSync(new SyncSetting(3601)).Result);
    }

    [Fact]
    public async Task ImportedFranchisesStartWithTheDefaults()
    {
        var f = await _w.Create("Restored", _w.Series("Restored One", "77"));
        var export = await new BackupService(_w.Store, _w.Settings).ExportAsync();
        using var other = new World();
        other.Settings.SetDefaults(new NewFranchiseDefaults(HideOriginals: true, InlineViewer: "disabled"), null);
        var result = await new BackupService(other.Store, other.Settings).ImportAsync(export);
        Assert.Contains(f.Document.Id, result.Restored);
        Assert.True(other.Settings.HidesOriginals(f.Document.Id));
        Assert.Equal("disabled", other.Settings.InlineViewerOf(f.Document.Id));
    }

    [Fact]
    public void AnOlderSettingsFileWithoutDefaultsStillReads()
    {
        File.WriteAllText(Path.Combine(_w.Root, "settings.json"), "{\"hideOriginals\":[],\"notInLibrary\":[]}");
        var settings = new FranchiseSettings(_w.Root, NullLogger<FranchiseSettings>.Instance);
        Assert.Null(settings.Problem);
        Assert.False(settings.HasCustomDefaults);
    }
}
