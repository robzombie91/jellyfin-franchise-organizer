using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Hiding;
using Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Identify for the franchise's own collection: matching it to a TMDB collection through Jellyfin's metadata providers.</summary>
public sealed class CollectionMetadataTests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();
    private readonly FakeMetadata _meta = new();

    public void Dispose() => _w.Dispose();

    private CollectionMetadataService Sut() => new(_w.Store, _w.Collections, _meta);

    private static CollectionMatch Match(string tmdb = "86311", string name = "The Avengers Collection")
        => new(name, 2012, "https://image.tmdb.org/t/p/original/a.jpg", "Earth's mightiest heroes.", new Dictionary<string, string> { ["Tmdb"] = tmdb }, "TheMovieDb");

    private async Task<(Guid Franchise, Guid Box)> Owned(string name = "Avengers")
    {
        var a = _w.Series(name + " A", Guid.NewGuid().ToString("N"));
        var f = await _w.Create(name, a);
        var box = _w.Collections.Put(name, CollectionProjector.MarkerFor(f.Document.Id)).Id;
        await _w.Store.SetCollectionIdAsync(f.Document.Id, box);
        _meta.States[box] = new CollectionMetadataState(new Dictionary<string, string>(), null, false, false, true);
        _w.Users.Visible.UnionWith([a.Id, box]);
        return (f.Document.Id, box);
    }

    [Fact]
    public async Task StatusSuggestsTheFranchiseNameAndShowsTheCollectionUnmatchedAndLocked()
    {
        var (id, box) = await Owned();
        var status = await Sut().StatusAsync(id);
        Assert.True(status.Available);
        Assert.Equal(box, status.CollectionId);
        Assert.Equal("Avengers", status.SearchName);
        Assert.Empty(status.ProviderIds);
        Assert.True(status.Locked);
    }

    [Fact]
    public async Task SearchGoesToTheFranchiseCollectionWithTheTrimmedName()
    {
        var (id, box) = await Owned();
        _meta.Results = [Match()];
        var results = await Sut().SearchAsync(id, "  Avengers  ", 2012, CancellationToken.None);
        Assert.Single(results);
        Assert.Equal((box, "Avengers", (int?)2012), _meta.Searches.Single());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("bad\u0001name")]
    public async Task SearchRefusesAnEmptyOrMalformedName(string? name)
    {
        var (id, _) = await Owned();
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Sut().SearchAsync(id, name, null, CancellationToken.None));
        Assert.Equal(FranchiseError.Invalid, ex.Error);
        Assert.Empty(_meta.Searches);
    }

    [Fact]
    public async Task SearchRefusesAnOverlongNameAndAnImpossibleYear()
    {
        var (id, _) = await Owned();
        await Assert.ThrowsAsync<FranchiseException>(() => Sut().SearchAsync(id, new string('a', CollectionMetadataService.MaxSearchLength + 1), null, CancellationToken.None));
        await Assert.ThrowsAsync<FranchiseException>(() => Sut().SearchAsync(id, "Avengers", 99, CancellationToken.None));
        Assert.Empty(_meta.Searches);
    }

    [Fact]
    public async Task ApplyMatchesTheOwnCollectionAndReturnsTheNewState()
    {
        var (id, box) = await Owned();
        var status = await Sut().ApplyAsync(id, Match(), true, CancellationToken.None);
        var applied = _meta.Applied.Single();
        Assert.Equal(box, applied.Collection);
        Assert.Equal("86311", applied.Match.ProviderIds["Tmdb"]);
        Assert.True(applied.ReplaceImages);
        Assert.Equal("86311", status.ProviderIds["Tmdb"]);
        Assert.False(status.Locked);
        Assert.True(status.HasPoster);
    }

    [Fact]
    public async Task ApplyNeverAcceptsTheFranchiseMarkerAsAProviderId()
    {
        var (id, _) = await Owned();
        var hostile = Match() with { ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "1", [FranchiseExternalId.ProviderKey.ToLowerInvariant()] = "someone-else" } };
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Sut().ApplyAsync(id, hostile, true, CancellationToken.None));
        Assert.Equal(FranchiseError.Invalid, ex.Error);
        Assert.Empty(_meta.Applied);
    }

    [Fact]
    public async Task ApplyNeedsAWellFormedProviderId()
    {
        var (id, _) = await Owned();
        foreach (var ids in new[]
        {
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["Tmdb"] = " " },
            new Dictionary<string, string> { ["Tm db"] = "1" },
            new Dictionary<string, string> { ["Tmdb"] = new string('1', 101) },
        })
        {
            await Assert.ThrowsAsync<FranchiseException>(() => Sut().ApplyAsync(id, Match() with { ProviderIds = ids }, true, CancellationToken.None));
        }

        await Assert.ThrowsAsync<FranchiseException>(() => Sut().ApplyAsync(id, null, true, CancellationToken.None));
        Assert.Empty(_meta.Applied);
    }

    [Fact]
    public void ValidationDropsAnythingButAWebImageAndKeepsTextBounded()
    {
        var clean = CollectionMetadataService.Validate(Match() with { ImageUrl = "file:///etc/passwd", Year = 3, Overview = new string('x', 30000), Provider = "bad\nname" });
        Assert.Null(clean.ImageUrl);
        Assert.Null(clean.Year);
        Assert.Null(clean.Provider);
        Assert.Equal(20000, clean.Overview!.Length);
        Assert.Equal("https://image.tmdb.org/t/p/w500/x.jpg", CollectionMetadataService.Validate(Match() with { ImageUrl = "https://image.tmdb.org/t/p/w500/x.jpg" }).ImageUrl);
    }

    [Fact]
    public async Task NothingIsChangedOnACollectionTheFranchiseDoesNotOwn()
    {
        var (id, box) = await Owned();
        _w.Collections.Sets[box] = _w.Collections.Sets[box] with { Marker = "another-franchise" };
        var status = await Sut().StatusAsync(id);
        Assert.False(status.Available);
        Assert.Contains("not the franchise's own", status.Reason);
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Sut().ApplyAsync(id, Match(), true, CancellationToken.None));
        Assert.Equal(FranchiseError.Conflict, ex.Error);
        await Assert.ThrowsAsync<FranchiseException>(() => Sut().SearchAsync(id, "Avengers", null, CancellationToken.None));
        await Assert.ThrowsAsync<FranchiseException>(() => Sut().RefreshAsync(id, CancellationToken.None));
        await Assert.ThrowsAsync<FranchiseException>(() => Sut().ForgetAsync(id, CancellationToken.None));
        Assert.Empty(_meta.Applied);
        Assert.Empty(_meta.Searches);
        Assert.Equal(0, _meta.Refreshes + _meta.Forgets);
    }

    [Fact]
    public async Task NothingIsChangedOnACollectionOutsideTheCollectionsFolder()
    {
        var (id, box) = await Owned();
        _w.Collections.Sets[box] = _w.Collections.Sets[box] with { IsManaged = false };
        await Assert.ThrowsAsync<FranchiseException>(() => Sut().ApplyAsync(id, Match(), true, CancellationToken.None));
        Assert.Empty(_meta.Applied);
    }

    [Fact]
    public async Task AFranchiseWithoutACollectionIsReportedNotFailed()
    {
        var f = await _w.Create("Lonely", _w.Series("Lonely A", "9"));
        var status = await Sut().StatusAsync(f.Document.Id);
        Assert.False(status.Available);
        Assert.Contains("Sync the franchise", status.Reason);
        Assert.Null(status.CollectionId);
        var missing = await Assert.ThrowsAsync<FranchiseException>(() => Sut().StatusAsync(Guid.NewGuid()));
        Assert.Equal(FranchiseError.NotFound, missing.Error);
    }

    [Fact]
    public async Task RefreshAndForgetGoToTheOwnCollection()
    {
        var (id, box) = await Owned();
        await Sut().ApplyAsync(id, Match(), true, CancellationToken.None);
        await Sut().RefreshAsync(id, CancellationToken.None);
        Assert.Equal(1, _meta.Refreshes);
        var status = await Sut().ForgetAsync(id, CancellationToken.None);
        Assert.Equal(1, _meta.Forgets);
        Assert.Empty(status.ProviderIds);
        Assert.True(status.Locked);
        Assert.Equal(box, status.CollectionId);
    }

    [Fact]
    public async Task AnUnreachableProviderIsReportedAsUnavailable()
    {
        var (id, _) = await Owned();
        _meta.Fail = true;
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Sut().SearchAsync(id, "Avengers", null, CancellationToken.None));
        Assert.Equal(FranchiseError.Unavailable, ex.Error);
        ex = await Assert.ThrowsAsync<FranchiseException>(() => Sut().ApplyAsync(id, Match(), true, CancellationToken.None));
        Assert.Equal(FranchiseError.Unavailable, ex.Error);
    }

    [Fact]
    public async Task ThePageShowsTheCollectionDescriptionOnlyWhenTheFranchiseHasNone()
    {
        var (id, box) = await Owned();
        var entries = new LibraryEntries(_w.Store, _w.Settings, _w.Resolver, _w.Users, NullLogger<LibraryEntries>.Instance);
        Assert.Null((await entries.PageInfoAsync(User, id))!.Description);
        _w.Users.Overviews[box] = "Earth's mightiest heroes.";
        Assert.Equal("Earth's mightiest heroes.", (await entries.PageInfoAsync(User, id))!.Description);
        _w.Settings.SetDescription(id, "Our own words.");
        Assert.Equal("Our own words.", (await entries.PageInfoAsync(User, id))!.Description);
        _w.Settings.SetDescription(id, null);
        _w.Users.Visible.Remove(box); // a collection the user cannot see lends nothing
        Assert.Null((await entries.PageInfoAsync(User, id))!.Description);
    }

    [Fact]
    public void TheControllerIsForAdministratorsOnly()
    {
        var authorize = typeof(CollectionMetadataController).GetCustomAttributes(true).OfType<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single();
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, authorize.Policy);
    }

    private sealed class FakeMetadata : ICollectionMetadata
    {
        public Dictionary<Guid, CollectionMetadataState> States { get; } = [];

        public List<(Guid Collection, string Name, int? Year)> Searches { get; } = [];

        public List<(Guid Collection, CollectionMatch Match, bool ReplaceImages)> Applied { get; } = [];

        public IReadOnlyList<CollectionMatch> Results { get; set; } = [];

        public int Refreshes { get; private set; }

        public int Forgets { get; private set; }

        public bool Fail { get; set; }

        public CollectionMetadataState? State(Guid collectionId) => States.GetValueOrDefault(collectionId);

        public Task<IReadOnlyList<CollectionMatch>> SearchAsync(Guid collectionId, string name, int? year, CancellationToken cancellationToken)
        {
            if (Fail) { throw new HttpRequestException("no route to host"); }
            Searches.Add((collectionId, name, year));
            return Task.FromResult(Results);
        }

        public Task ApplyAsync(Guid collectionId, CollectionMatch match, bool replaceImages, CancellationToken cancellationToken)
        {
            if (Fail) { throw new HttpRequestException("no route to host"); }
            Applied.Add((collectionId, match, replaceImages));
            States[collectionId] = new CollectionMetadataState(match.ProviderIds, match.Overview, true, true, false);
            return Task.CompletedTask;
        }

        public Task RefreshAsync(Guid collectionId, CancellationToken cancellationToken)
        {
            Refreshes++;
            return Task.CompletedTask;
        }

        public Task ForgetAsync(Guid collectionId, CancellationToken cancellationToken)
        {
            Forgets++;
            States[collectionId] = new CollectionMetadataState(new Dictionary<string, string>(), null, false, false, true);
            return Task.CompletedTask;
        }
    }
}
