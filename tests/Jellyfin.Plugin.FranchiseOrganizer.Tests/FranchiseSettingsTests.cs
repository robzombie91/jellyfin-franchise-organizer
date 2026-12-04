using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

public sealed class FranchiseSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fo-settings-" + Guid.NewGuid().ToString("N"));

    public FranchiseSettingsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void SortNameAndArtworkAreOptionalPersistAndClear()
    {
        var id = Guid.NewGuid();
        var poster = Guid.NewGuid();
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.Null(s.SortNameOf(id));
        Assert.Equal(new FranchiseArtwork(null, null), s.ArtworkOf(id));
        s.SetSortName(id, "  Zeta Saga  ");
        s.SetArtwork(id, new FranchiseArtwork(poster, null));
        var again = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.Equal("Zeta Saga", again.SortNameOf(id));
        Assert.Equal(poster, again.ArtworkOf(id).PosterSourceId);
        again.SetSortName(id, " ");
        again.SetArtwork(id, new FranchiseArtwork(null, null));
        var cleared = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.Null(cleared.SortNameOf(id));
        Assert.Equal(new FranchiseArtwork(null, null), cleared.ArtworkOf(id));
        Assert.ThrowsAny<Exception>(() => cleared.SetSortName(id, new string('x', FranchiseSettings.MaxSortName + 1)));
    }

    [Fact]
    public void ALegacyFileRoundTripsWithoutGainingNewProperties()
    {
        var id = Guid.NewGuid();
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        s.SetHideOriginals(id, true);
        var path = Path.Combine(_root, "settings.json");
        var before = File.ReadAllText(path);
        Assert.DoesNotContain("sortNames", before);
        Assert.DoesNotContain("artwork", before);
        var again = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        again.SetShowInLibrary(id, false);
        again.SetShowInLibrary(id, true);
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void HidingIsOffByDefaultAndPersistsSeparately()
    {
        var id = Guid.NewGuid();
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.False(s.HidesOriginals(id));
        var g = s.Generation;
        s.SetHideOriginals(id, true);
        Assert.True(s.HidesOriginals(id));
        Assert.NotEqual(g, s.Generation);
        Assert.True(new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).HidesOriginals(id));
        s.SetHideOriginals(id, false);
        Assert.False(new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).HidesOriginals(id));
    }

    [Fact]
    public void UnreadableSettingsFailOpen()
    {
        File.WriteAllText(Path.Combine(_root, "settings.json"), "{ not json");
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.Empty(s.HiddenOriginals());
    }

    [Fact]
    public void LibraryCardIsOnByDefaultAndTheTwoSettingsDoNotDisturbEachOther()
    {
        var id = Guid.NewGuid();
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.True(s.ShowsInLibrary(id));
        s.SetShowInLibrary(id, false);
        s.SetHideOriginals(id, true);
        var again = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.False(again.ShowsInLibrary(id));
        Assert.True(again.HidesOriginals(id));
        again.SetShowInLibrary(id, true);
        Assert.True(new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).HidesOriginals(id));
    }

    [Fact]
    public void AFileFromTheOlderVersionWithoutTheNewPropertyMeansShown()
    {
        var id = Guid.NewGuid();
        File.WriteAllText(Path.Combine(_root, "settings.json"), $"{{\"hideOriginals\":[\"{id}\"]}}");
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.True(s.ShowsInLibrary(id));
        Assert.True(s.HidesOriginals(id));
    }

    [Fact]
    public void DisplayLibrariesAreAutomaticByDefaultPersistAndClear()
    {
        var id = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.Empty(s.DisplayLibrariesOf(id));
        var g = s.Generation;
        s.SetDisplayLibraries(id, new[] { b, a, a, Guid.Empty });
        Assert.NotEqual(g, s.Generation);
        Assert.Equal(new[] { a, b }.Order(), new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).DisplayLibrariesOf(id).Select(l => l.Id).Order());
        g = s.Generation;
        s.SetDisplayLibraries(id, new[] { a, b }); // same content: nothing written
        Assert.Equal(g, s.Generation);
        s.SetDisplayLibraries(id, Array.Empty<Guid>());
        Assert.Empty(new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).DisplayLibrariesOf(id));
        Assert.Contains("\"displayLibraries\": null", File.ReadAllText(Path.Combine(_root, "settings.json")));
    }

    [Fact]
    public void LegacySettingsFilesLoadAsAutomaticAndKeepEverythingElse()
    {
        var id = Guid.NewGuid();
        File.WriteAllText(Path.Combine(_root, "settings.json"), $"{{\"hideOriginals\":[\"{id}\"],\"notInLibrary\":[],\"descriptions\":{{\"{id}\":\"kept\"}}}}");
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        Assert.Empty(s.DisplayLibrariesOf(id));
        Assert.True(s.HidesOriginals(id));
        Assert.Equal("kept", s.DescriptionOf(id));
        s.SetDisplayLibraries(id, new[] { Guid.NewGuid() });
        Assert.True(s.HidesOriginals(id)); // writing the new field keeps the old ones
        Assert.Equal("kept", new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).DescriptionOf(id));
    }

    [Fact]
    public void DisplayLibrarySettingsDoNotDisturbHidingOrTheCard()
    {
        var id = Guid.NewGuid();
        var s = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance);
        s.SetHideOriginals(id, true);
        s.SetShowInLibrary(id, false);
        s.SetDisplayLibraries(id, new[] { Guid.NewGuid() });
        s.SetDisplayLibraries(id, Array.Empty<Guid>());
        Assert.True(s.HidesOriginals(id));
        Assert.False(s.ShowsInLibrary(id));
    }

    [Fact]
    public void UnreadableSettingsMeanAutomaticPlacement()
    {
        File.WriteAllText(Path.Combine(_root, "settings.json"), "{ not json");
        Assert.Empty(new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).DisplayLibraries());
    }

    [Fact]
    public void DisplayLibraryNamesAndPathsPersistForRenameTracking()
    {
        var id = Guid.NewGuid();
        var lib = Guid.NewGuid();
        new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).SetDisplayLibraries(id, [new DisplayLibrary(lib, "Anime", ["/media/tv"])]);
        var back = new FranchiseSettings(_root, NullLogger<FranchiseSettings>.Instance).DisplayLibrariesOf(id).Single();
        Assert.Equal((lib, "Anime"), (back.Id, back.Name));
        Assert.Equal(["/media/tv"], back.Locations);
    }
}
