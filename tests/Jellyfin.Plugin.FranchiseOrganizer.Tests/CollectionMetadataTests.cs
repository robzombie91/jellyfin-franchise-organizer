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

    private CollectionMetadataService Sut() => new(_w.Store, _w.Collections, _meta, _w.Resolver, _w.Settings);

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

    private async Task<(Guid Franchise, Guid Box, Library.MediaItem[] Movies)> Movies(params (string? Tmdb, string? Name, string? Tvdb)[] movies)
    {
        var items = movies.Select((m, i) => _w.Library.Add("Movie " + i, Model.MediaKind.Movie, ids: ("Tmdb", (100 + i).ToString(System.Globalization.CultureInfo.InvariantCulture)))).ToArray();
        for (var i = 0; i < items.Length; i++)
        {
            _meta.Members[items[i].Id] = new MemberCollections(items[i].Id, true, movies[i].Tmdb, movies[i].Name, Jellyfin.JellyfinCollectionMetadata.SplitLists(movies[i].Tvdb));
        }

        var f = await _w.Create("Saga", items);
        var box = _w.Collections.Put("Saga", CollectionProjector.MarkerFor(f.Document.Id)).Id;
        await _w.Store.SetCollectionIdAsync(f.Document.Id, box);
        _meta.States[box] = new CollectionMetadataState(new Dictionary<string, string>(), null, false, false, true);
        return (f.Document.Id, box, items);
    }

    [Fact]
    public async Task SuggestionsCountTheMoviesInEachTmdbCollection()
    {
        var (id, _, _) = await Movies(("10", "Saga Collection", null), ("10", "Saga Collection", null), ("20", "Other", null), (null, null, null));
        var s = await Sut().SuggestionsAsync(id);
        Assert.Equal([("10", "Saga Collection", 2, 4), ("20", "Other", 1, 4)], s.Tmdb.Select(x => (x.Id, x.Name, x.Members, x.Movies)));
        Assert.False(s.TvdbAvailable);
        Assert.Empty(s.TvdbLists); // the TheTVDB plugin is not installed
    }

    [Fact]
    public async Task TvdbListsAreSuggestedOnlyWithThePluginAndCanBeSavedAndRemoved()
    {
        var (id, box, _) = await Movies((null, null, "5;6;"), (null, null, "5;"), (null, null, "x;7"));
        var s = await Sut().SuggestionsAsync(id);
        Assert.Empty(s.TvdbLists);
        await Assert.ThrowsAsync<FranchiseException>(() => Sut().SetTvdbListAsync(id, "5", CancellationToken.None));

        _meta.Tvdb = true;
        s = await Sut().SuggestionsAsync(id);
        Assert.Equal([("5", 2, 3), ("6", 1, 3), ("7", 1, 3)], s.TvdbLists.Select(x => (x.Id, x.Members, x.Total)));
        Assert.StartsWith("https://www.thetvdb.com/", s.TvdbLists[0].Url, StringComparison.Ordinal);

        var status = await Sut().SetTvdbListAsync(id, " 5 ", CancellationToken.None);
        Assert.Equal("5", status.TvdbList);
        Assert.Empty(status.ProviderIds); // a list alone is not a match
        Assert.Equal("5", (await Sut().SuggestionsAsync(id)).TvdbList);
        Assert.Equal(FranchiseError.Invalid, (await Assert.ThrowsAsync<FranchiseException>(() => Sut().SetTvdbListAsync(id, "5; DROP", CancellationToken.None))).Error);

        Assert.Null((await Sut().SetTvdbListAsync(id, null, CancellationToken.None)).TvdbList);
        Assert.False(_meta.States[box].ProviderIds.ContainsKey("TvdbCollection"));
    }

    [Fact]
    public void AMatchNeverCarriesTheTvdbListKey()
    {
        var clean = CollectionMetadataService.Validate(new CollectionMatch("x", null, null, null, new Dictionary<string, string> { ["Tmdb"] = "1", ["TvdbCollection"] = "9" }, null));
        Assert.Equal(["Tmdb"], clean.ProviderIds.Keys);
    }

    [Fact]
    public async Task AutomaticMatchNeedsAClearMajorityOfTheMovies()
    {
        var (id, box, _) = await Movies(("10", "Saga Collection", null), ("10", "Saga Collection", null), ("20", "Other", null), (null, null, null));
        Assert.False(await Sut().AutoMatchAsync(id, CancellationToken.None)); // 2 of 4 is not more than half
        Assert.Empty(_meta.Applied);

        var (id2, box2, _) = await Movies(("10", "Saga Collection", null), ("10", "Saga Collection", null), ("20", "Other", null));
        Assert.True(await Sut().AutoMatchAsync(id2, CancellationToken.None));
        var applied = _meta.Applied.Single();
        Assert.Equal(box2, applied.Collection);
        Assert.Equal("10", applied.Match.ProviderIds["Tmdb"]);

        Assert.False(await Sut().AutoMatchAsync(id2, CancellationToken.None)); // already matched: left alone
        Assert.Single(_meta.Applied);
    }

    [Fact]
    public async Task NewFranchisesAreMatchedOnlyWhenTheDefaultsSaySoAndNeverFail()
    {
        var (id, _, _) = await Movies(("10", "Saga Collection", null), ("10", "Saga Collection", null));
        Assert.False(await Sut().MatchNewFranchiseAsync(id, _w.Settings));
        _w.Settings.SetDefaults(new NewFranchiseDefaults(MatchCollection: true), null);
        _meta.Fail = true;
        Assert.False(await Sut().MatchNewFranchiseAsync(id, _w.Settings)); // the provider is unreachable: no match, no error
        _meta.Fail = false;
        Assert.True(await Sut().MatchNewFranchiseAsync(id, _w.Settings));
    }

    [Fact]
    public void TheControllerIsForAdministratorsOnly()
    {
        var authorize = typeof(CollectionMetadataController).GetCustomAttributes(true).OfType<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single();
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, authorize.Policy);
    }

    [Fact]
    public async Task TheCollectionGetsTheFranchisePagesArtworkFirstMemberWithAnImageByDefault()
    {
        var a = _w.Series("Saga A", "101");
        var b = _w.Series("Saga B", "102");
        var f = await _w.Create("Saga", a, b);
        var id = f.Document.Id;
        var box = _w.Collections.Put("Saga", CollectionProjector.MarkerFor(id)).Id;
        await _w.Store.SetCollectionIdAsync(id, box);
        var posterB = new ArtworkFile("/library/b/poster.jpg", "b1");
        _meta.Images[(b.Id, ArtworkSlot.Poster)] = posterB;

        Assert.Equal(1, await Sut().SyncArtworkAsync(id, CancellationToken.None));
        Assert.Equal(posterB, _meta.Artwork[(box, ArtworkSlot.Poster)]); // A has no poster, so B's
        Assert.False(_meta.Artwork.ContainsKey((box, ArtworkSlot.Backdrop))); // nothing to give, nothing written
        Assert.Equal(0, await Sut().SyncArtworkAsync(id, CancellationToken.None)); // unchanged: no write

        // The administrator's chosen member wins once it has an image; until then the automatic choice stays.
        var sourceA = f.Document.Sources.Single(x => _w.Resolver.Resolve(x.Ref).Item?.Id == a.Id).Id;
        _w.Settings.Apply(id, new PresentationChange(Artwork: new FranchiseArtwork(sourceA, sourceA)), null);
        Assert.Equal(0, await Sut().SyncArtworkAsync(id, CancellationToken.None));
        var posterA = new ArtworkFile("/library/a/poster.png", "a1");
        var backdropA = new ArtworkFile("/library/a/backdrop.jpg", "a2");
        _meta.Images[(a.Id, ArtworkSlot.Poster)] = posterA;
        _meta.Images[(a.Id, ArtworkSlot.Backdrop)] = backdropA;
        Assert.Equal(2, await Sut().SyncArtworkAsync(id, CancellationToken.None));
        Assert.Equal(posterA, _meta.Artwork[(box, ArtworkSlot.Poster)]);
        Assert.Equal(backdropA, _meta.Artwork[(box, ArtworkSlot.Backdrop)]);

        // When no member has an image any more, the copy goes.
        _meta.Images.Clear();
        Assert.Equal(2, await Sut().SyncArtworkAsync(id, CancellationToken.None));
        Assert.Null(_meta.Artwork[(box, ArtworkSlot.Poster)]);
    }

    [Fact]
    public async Task AnUploadedPosterIsWhatTheCollectionGets()
    {
        var (id, box) = await Owned();
        var member = _w.Resolver.Resolve((await _w.Store.GetAsync(id))!.Document.Sources[0].Ref).Item!.Id;
        _meta.Images[(member, ArtworkSlot.Poster)] = new ArtworkFile("/library/a/poster.jpg", "a1");
        var (token, _) = _w.Settings.Images.Stage(Phase911Tests.Png());
        var upload = _w.Settings.Images.Commit(id, ArtworkSlot.Poster, token);
        _w.Settings.Apply(id, new PresentationChange(Artwork: new FranchiseArtwork(null, null, upload)), null);

        await Sut().SyncArtworkAsync(id, CancellationToken.None);
        var copied = _meta.Artwork[(box, ArtworkSlot.Poster)]!;
        Assert.Equal(_w.Settings.Images.PathOf(id, upload), copied.Path);
        Assert.Equal("upload|" + upload.Sha256, copied.Key);
    }

    [Fact]
    public async Task ACollectionThatIsNotTheFranchisesOwnGetsNoArtwork()
    {
        var (id, box) = await Owned();
        var member = _w.Resolver.Resolve((await _w.Store.GetAsync(id))!.Document.Sources[0].Ref).Item!.Id;
        _meta.Images[(member, ArtworkSlot.Poster)] = new ArtworkFile("/library/a/poster.jpg", "a1");
        _w.Collections.Sets[box] = _w.Collections.Sets[box] with { Marker = "another-franchise" };
        Assert.Equal(0, await Sut().SyncArtworkAsync(id, CancellationToken.None));
        Assert.Equal(0, _meta.ArtworkWrites);

        // Without the settings (an older caller), nothing is attempted either.
        _w.Collections.Sets[box] = _w.Collections.Sets[box] with { Marker = CollectionProjector.MarkerFor(id) };
        Assert.Equal(0, await new CollectionMetadataService(_w.Store, _w.Collections, _meta, _w.Resolver).SyncArtworkAsync(id, CancellationToken.None));
        Assert.Equal(1, await Sut().SyncArtworkAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task MatchingOrForgettingPutsTheFranchisesArtworkBackWhereNothingElseIs()
    {
        var (id, box) = await Owned();
        var member = _w.Resolver.Resolve((await _w.Store.GetAsync(id))!.Document.Sources[0].Ref).Item!.Id;
        _meta.Images[(member, ArtworkSlot.Backdrop)] = new ArtworkFile("/library/a/backdrop.jpg", "a1");
        await Sut().ApplyAsync(id, Match(), true, CancellationToken.None);
        Assert.NotNull(_meta.Artwork[(box, ArtworkSlot.Backdrop)]);
        _meta.Artwork.Clear();
        await Sut().ForgetAsync(id, CancellationToken.None);
        Assert.NotNull(_meta.Artwork[(box, ArtworkSlot.Backdrop)]);
    }

    [Fact]
    public void ThePluginsCopiesAreNamedByTheirSlotAndImage()
    {
        var a = JellyfinCollectionMetadata.CopyName(ArtworkSlot.Poster, new ArtworkFile("/x/poster.JPEG", "k1"));
        Assert.Matches("^fo-poster-[0-9a-f]{16}\\.jpg$", a);
        Assert.Equal(a, JellyfinCollectionMetadata.CopyName(ArtworkSlot.Poster, new ArtworkFile("/elsewhere/p.jpeg", "k1"))); // the key decides, not the path
        Assert.NotEqual(a, JellyfinCollectionMetadata.CopyName(ArtworkSlot.Poster, new ArtworkFile("/x/poster.jpg", "k2")));
        var b = JellyfinCollectionMetadata.CopyName(ArtworkSlot.Backdrop, new ArtworkFile("/x/fanart.webp", "k1"));
        Assert.Matches("^fo-backdrop-[0-9a-f]{16}\\.webp$", b);
        Assert.True(JellyfinCollectionMetadata.IsCopyName(a, ArtworkSlot.Poster));
        Assert.False(JellyfinCollectionMetadata.IsCopyName(a, ArtworkSlot.Backdrop));
        Assert.True(JellyfinCollectionMetadata.IsCopyName(b, ArtworkSlot.Backdrop));
        foreach (var name in new[] { "poster.jpg", "folder.jpg", "backdrop.jpg", "fo-posterx.jpg", null })
        {
            Assert.False(JellyfinCollectionMetadata.IsCopyName(name, ArtworkSlot.Poster));
        }
    }

    [Fact]
    public async Task ReconcilingGivesEveryCollectionItsArtworkAndAFailureStopsNothing()
    {
        await _w.Create("One", _w.Series("One A", "201"));
        await _w.Create("Two", _w.Series("Two A", "202"));
        var called = new List<Guid>();
        using var reconciler = new Reconciliation.Reconciler(_w.Store, _w.Projector, _w.Root, NullLogger<Reconciliation.Reconciler>.Instance, (id, _) =>
        {
            called.Add(id);
            return called.Count == 1 ? throw new IOException("disk full") : Task.FromResult(1);
        });
        var report = await reconciler.RunAsync();
        Assert.Equal(2, called.Count);
        Assert.Equal(2, report.Franchises.Count);
        Assert.All(report.Franchises, f => Assert.NotEqual(ProjectionStatus.Failed, f.Status));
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

        public bool Tvdb { get; set; }

        public Dictionary<Guid, MemberCollections> Members { get; } = [];

        public bool TvdbAvailable => Tvdb;

        public Dictionary<(Guid Item, ArtworkSlot Slot), ArtworkFile> Images { get; } = [];

        public Dictionary<(Guid Collection, ArtworkSlot Slot), ArtworkFile?> Artwork { get; } = [];

        public int ArtworkWrites { get; private set; }

        public ArtworkFile? ItemImage(Guid itemId, ArtworkSlot slot) => Images.GetValueOrDefault((itemId, slot));

        public Task<bool> SetArtworkAsync(Guid collectionId, ArtworkSlot slot, ArtworkFile? file, CancellationToken cancellationToken)
        {
            if (Artwork.GetValueOrDefault((collectionId, slot)) == file) { return Task.FromResult(false); }
            Artwork[(collectionId, slot)] = file;
            ArtworkWrites++;
            return Task.FromResult(true);
        }

        public IReadOnlyList<MemberCollections> MembersOf(IEnumerable<Guid> itemIds) => itemIds.Where(Members.ContainsKey).Select(i => Members[i]).ToList();

        public Task SetProviderIdAsync(Guid collectionId, string key, string? value, CancellationToken cancellationToken)
        {
            var old = States[collectionId];
            var ids = new Dictionary<string, string>(old.ProviderIds, StringComparer.OrdinalIgnoreCase);
            if (value is null) { ids.Remove(key); } else { ids[key] = value; }
            States[collectionId] = old with { ProviderIds = ids };
            return Task.CompletedTask;
        }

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
