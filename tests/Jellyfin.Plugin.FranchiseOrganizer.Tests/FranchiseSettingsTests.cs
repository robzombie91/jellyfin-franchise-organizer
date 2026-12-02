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
}
