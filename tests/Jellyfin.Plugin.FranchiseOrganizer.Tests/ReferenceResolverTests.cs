using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>SG-1 and SG-2.</summary>
public sealed class ReferenceResolverTests
{
    private readonly FakeLibrary _library = new();

    private ResolveResult Resolve(MediaRef reference) => new ReferenceResolver(_library).Resolve(reference);

    private MediaItem Add(string name, string? path = null, params (string, string)[] ids) => _library.Add(name, path: path, ids: ids);

    private void AssertResolves(MediaRef reference, MediaItem expected)
    {
        var result = Resolve(reference);
        Assert.Equal(ResolutionStatus.Resolved, result.Status);
        Assert.Equal(expected.Id, result.Item!.Id);
    }

    private void AssertAmbiguous(MediaRef reference, int candidates)
    {
        var result = Resolve(reference);
        Assert.Equal(ResolutionStatus.Ambiguous, result.Status);
        Assert.Null(result.Item);
        Assert.Equal(candidates, result.Candidates.Count);
    }

    [Fact]
    public void CachedIdWithMatchingIdentityResolves()
    {
        var item = Add("Kai", ids: [("Tvdb", "1"), ("Imdb", "tt1")]);
        AssertResolves(item.ToRef(), item);
    }

    [Fact]
    public void VerifiedCachedIdWinsOverADuplicate()
    {
        var item = Add("Kai", ids: ("Tvdb", "1"));
        Add("Kai copy", ids: ("Tvdb", "1"));
        AssertResolves(item.ToRef(), item);
    }

    [Fact]
    public void RenamedItemResolvesThroughProviderIds()
    {
        var old = Add("Kai", "/media/old", ("Tvdb", "1"));
        var reference = old.ToRef();
        _library.Items.Clear();
        var renamed = Add("Kai", "/media/new", ("Tvdb", "1"));
        AssertResolves(reference, renamed);
    }

    [Fact]
    public void DifferentIdentityAtTheCachedIdIsRejected()
    {
        var item = Add("Kai", ids: ("Tvdb", "1"));
        var reference = item.ToRef();
        // Same ID and path, different content.
        _library.Items[0] = item with { ProviderIds = new Dictionary<string, string> { ["Tvdb"] = "999" } };
        Assert.Equal(ResolutionStatus.Missing, Resolve(reference).Status);
    }

    [Fact]
    public void RejectedCachedIdFallsThroughToProviderIds()
    {
        var item = Add("Kai", ids: ("Tvdb", "1"));
        var reference = item.ToRef();
        _library.Items[0] = item with { ProviderIds = new Dictionary<string, string> { ["Tvdb"] = "999" } };
        var moved = Add("Kai moved", ids: ("Tvdb", "1"));
        AssertResolves(reference, moved);
    }

    [Fact]
    public void WrongKindAtTheCachedIdIsRejected()
    {
        var item = Add("Kai", ids: ("Tvdb", "1"));
        var reference = item.ToRef();
        _library.Items[0] = item with { Kind = MediaKind.Movie };
        Assert.Equal(ResolutionStatus.Missing, Resolve(reference).Status);
    }

    [Fact]
    public void CachedItemThatLostItsProviderIdsIsNotTrustedEvenAtTheSamePath()
    {
        var item = Add("Kai", ids: ("Tvdb", "1"));
        var reference = item.ToRef();
        _library.Items[0] = item with { ProviderIds = new Dictionary<string, string>() };
        Assert.Equal(ResolutionStatus.Missing, Resolve(reference).Status);
    }

    [Fact]
    public void TwoCandidatesAreAmbiguous()
    {
        var reference = Add("Kai", "/media/old", ("Tvdb", "1")).ToRef();
        _library.Items.Clear();
        Add("Kai A", "/media/old-looking", ("Tvdb", "1"));
        Add("Kai B", ids: ("Tvdb", "1"));
        AssertAmbiguous(reference, 2);
    }

    [Fact]
    public void ProviderIdsPointingToDifferentItemsAreAmbiguous()
    {
        var reference = Add("Kai", ids: [("Tvdb", "1"), ("Tmdb", "2")]).ToRef();
        _library.Items.Clear();
        Add("A", ids: ("Tvdb", "1"));
        Add("B", ids: ("Tmdb", "2"));
        AssertAmbiguous(reference, 2);
    }

    [Fact]
    public void SingleCandidateWithAConflictingIdIsAmbiguous()
    {
        var reference = Add("Kai", ids: [("Tvdb", "1"), ("Tmdb", "2")]).ToRef();
        _library.Items.Clear();
        Add("A", ids: [("Tvdb", "1"), ("Tmdb", "3")]);
        AssertAmbiguous(reference, 1);
    }

    [Fact]
    public void ReferenceWithoutProviderIdsNeedsTheExactPath()
    {
        var item = Add("Home video", "/media/Home");
        var reference = item.ToRef() with { LastItemId = Guid.NewGuid() };
        AssertResolves(reference, item);
        Assert.Equal(ResolutionStatus.Missing, Resolve(reference with { Path = "/media/home" }).Status);
    }

    [Fact]
    public void DeletedItemIsMissing()
    {
        var reference = Add("Kai", ids: ("Tvdb", "1")).ToRef();
        _library.Items.Clear();
        Assert.Equal(ResolutionStatus.Missing, Resolve(reference).Status);
    }
}
