using Jellyfin.Plugin.FranchiseOrganizer.Hiding;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

public sealed class LibraryEntriesTests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private LibraryEntries Sut() => new(_w.Store, _w.Settings, _w.Resolver, _w.Users, NullLogger<LibraryEntries>.Instance);

    private async Task<(StoredFranchise F, MediaItem A, MediaItem B, Guid Box)> Franchise(string name = "Saga")
    {
        var a = _w.Series(name + " A", Guid.NewGuid().ToString("N"));
        var b = _w.Series(name + " B", Guid.NewGuid().ToString("N"));
        var f = await _w.Create(name, a, b);
        var box = Guid.NewGuid();
        f = await _w.Store.SetCollectionIdAsync(f.Document.Id, box);
        _w.Users.Visible.UnionWith([a.Id, b.Id, box]);
        return (f, a, b, box);
    }

    [Fact]
    public async Task ShownByDefaultInEachLibraryHoldingAVisibleMemberAndHidesNothing()
    {
        var (f, a, b, box) = await Franchise();
        var anime = Guid.NewGuid();
        _w.Users.Libraries[b.Id] = [anime];
        var entry = (await Sut().ForUserAsync(User)).Franchises.Single();
        Assert.Equal(f.Document.Id, entry.FranchiseId);
        Assert.Equal(new[] { FakeUserLibrary.DefaultLibrary, anime }.Order(), entry.LibraryIds.Order());
        Assert.False(entry.HideOriginals);
        Assert.Empty(entry.MemberIds);
        Assert.Equal(box, entry.CollectionId);
        Assert.Equal(a.Id, entry.ImageItemId); // the collection has no image
        _w.Users.WithImage.Add(box);
        _w.Users.LibraryChanges++;
        Assert.Equal(box, (await Sut().ForUserAsync(User)).Franchises.Single().ImageItemId);
    }

    [Fact]
    public async Task OptOutRemovesTheCardAtOnceAndOptInRestoresIt()
    {
        var (f, _, _, _) = await Franchise();
        var sut = Sut();
        Assert.Single((await sut.ForUserAsync(User)).Franchises);
        _w.Settings.SetShowInLibrary(f.Document.Id, false);
        Assert.Empty((await sut.ForUserAsync(User)).Franchises);
        _w.Settings.SetShowInLibrary(f.Document.Id, true);
        Assert.Single((await sut.ForUserAsync(User)).Franchises);
    }

    [Fact]
    public async Task HidingNeedsTheCardAndIsListedOnlyWhenOn()
    {
        var (f, a, b, _) = await Franchise();
        _w.Settings.SetHideOriginals(f.Document.Id, true);
        var entry = (await Sut().ForUserAsync(User)).Franchises.Single();
        Assert.True(entry.HideOriginals);
        Assert.Equal(new[] { a.Id, b.Id }.Order(), entry.MemberIds.Order());
        _w.Settings.SetShowInLibrary(f.Document.Id, false);
        Assert.Empty((await Sut().ForUserAsync(User)).Franchises); // card off: originals stay visible
    }

    [Fact]
    public async Task UsersWhoSeeNoMemberGetNoCardAndPartialAccessGetsPartialLibraries()
    {
        var (_, a, b, box) = await Franchise();
        var other = Guid.NewGuid();
        _w.Users.Libraries[b.Id] = [other];
        _w.Users.Visible.Remove(b.Id);
        Assert.Equal([FakeUserLibrary.DefaultLibrary], (await Sut().ForUserAsync(User)).Franchises.Single().LibraryIds);
        _w.Users.Visible.Remove(a.Id);
        _w.Users.Visible.Remove(box);
        _w.Users.LibraryChanges++;
        Assert.Empty((await Sut().ForUserAsync(User)).Franchises);
    }

    [Fact]
    public async Task InvisibleCollectionStillAllowsTheCardButNotTheCollectionId()
    {
        var (_, _, _, box) = await Franchise();
        _w.Users.Visible.Remove(box);
        var entry = (await Sut().ForUserAsync(User)).Franchises.Single();
        Assert.Null(entry.CollectionId);
    }

    [Fact]
    public async Task ComputingNeverWritesAFranchiseOrACollection()
    {
        var (f, _, _, _) = await Franchise();
        var before = File.ReadAllText(_w.MainFile(f.Document.Id));
        var writes = _w.Collections.Writes.Count;
        _ = await Sut().ForUserAsync(User);
        Assert.Equal(before, File.ReadAllText(_w.MainFile(f.Document.Id)));
        Assert.Equal(writes, _w.Collections.Writes.Count);
    }

    [Fact]
    public async Task ArtworkFallsBackFromTheCollectionToTheFirstMemberWithArtworkToNothing()
    {
        var (f, a, b, box) = await Franchise();
        var id = f.Document.Id;
        var info = (await Sut().PageInfoAsync(User, id))!;
        Assert.Null(info.PosterItemId);
        Assert.Null(info.BackdropItemId);
        Assert.Equal([a.Id, b.Id], info.MemberIds);
        _w.Users.WithImage.Add(b.Id); // only the second member has a poster
        _w.Users.WithBackdrop.Add(a.Id);
        info = (await Sut().PageInfoAsync(User, id))!;
        Assert.Equal(b.Id, info.PosterItemId);
        Assert.Equal(a.Id, info.BackdropItemId);
        Assert.Equal(b.Id, (await Sut().ForUserAsync(User)).Franchises.Single().ImageItemId);
        _w.Users.WithImage.Add(box);
        _w.Users.WithBackdrop.Add(box);
        info = (await Sut().PageInfoAsync(User, id))!;
        Assert.Equal((box, box), (info.PosterItemId, info.BackdropItemId));
    }

    [Fact]
    public async Task PageInfoOnlyShowsWhatTheUserCanSeeAndNothingForAHiddenFranchise()
    {
        var (f, a, b, _) = await Franchise();
        _w.Users.WithImage.Add(a.Id);
        _w.Users.Visible.Remove(a.Id);
        var info = (await Sut().PageInfoAsync(User, f.Document.Id))!;
        Assert.Equal([b.Id], info.MemberIds);
        Assert.Null(info.PosterItemId); // the member the user cannot see is never used for artwork
        _w.Users.Visible.Remove(b.Id);
        Assert.Null(await Sut().PageInfoAsync(User, f.Document.Id));
        Assert.Null(await Sut().PageInfoAsync(User, Guid.NewGuid()));
    }

    [Fact]
    public async Task CustomDescriptionIsStoredInSettingsOnlyAndSurvivesReload()
    {
        var (f, _, _, _) = await Franchise();
        var before = File.ReadAllText(_w.MainFile(f.Document.Id));
        _w.Settings.SetDescription(f.Document.Id, "  Our own text  ");
        Assert.Equal("Our own text", (await Sut().PageInfoAsync(User, f.Document.Id))!.Description);
        Assert.Equal("Our own text", new FranchiseSettings(_w.Root, NullLogger<FranchiseSettings>.Instance).DescriptionOf(f.Document.Id));
        Assert.Equal(before, File.ReadAllText(_w.MainFile(f.Document.Id))); // the franchise document is untouched
        _w.Settings.SetDescription(f.Document.Id, "  ");
        Assert.Null((await Sut().PageInfoAsync(User, f.Document.Id))!.Description);
        Assert.ThrowsAny<Exception>(() => _w.Settings.SetDescription(f.Document.Id, new string('x', FranchiseSettings.MaxDescription + 1)));
    }
}
