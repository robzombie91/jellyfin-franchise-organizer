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

    private void AssertNeedsApproval(MediaRef reference, MediaItem candidate)
    {
        var result = Resolve(reference);
        Assert.Equal(ResolutionStatus.ReplacementCandidate, result.Status);
        Assert.Null(result.Item);
        Assert.Equal(candidate.Id, Assert.Single(result.Candidates).Id);
    }

    /// <summary>SG-9: an independent copy never silently replaces the selected series.</summary>
    [Fact]
    public void ExistingCopyIsOnlyOfferedWhenTheOriginalDisappears()
    {
        var original = Add("Kai", "/media/tv/Kai", ("Tvdb", "1"));
        var copy = Add("Kai", "/media/other/Kai", ("Tvdb", "1"));
        var reference = original.ToRef();
        AssertResolves(reference, original);

        _library.Items.Remove(original);
        AssertNeedsApproval(reference, copy);

        _library.Items.Add(original);
        AssertResolves(reference, original);
    }

    [Fact]
    public void RenamedItemNeedsApproval()
    {
        var reference = Add("Kai", "/media/old", ("Tvdb", "1")).ToRef();
        _library.Items.Clear();
        AssertNeedsApproval(reference, Add("Kai", "/media/new", ("Tvdb", "1")));
    }

    [Fact]
    public void NewIdAtTheOriginalPathIsRecoveredAutomatically()
    {
        var reference = Add("Kai", "/media/Kai", ("Tvdb", "1")).ToRef();
        _library.Items.Clear();
        AssertResolves(reference, Add("Kai", "/media/Kai", ("Tvdb", "1")));
    }

    /// <summary>M-1: a changed ID must not turn the original into an ambiguity.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OriginalWithANewIdIsRecoveredDespiteCopiesElsewhere(int copies)
    {
        var reference = Add("Kai", "/media/Kai", ("Tvdb", "1")).ToRef();
        _library.Items.Clear();
        for (var i = 0; i < copies; i++) { Add("Copy", $"/media/other{i}/Kai", ("Tvdb", "1")); }
        AssertResolves(reference, Add("Kai", "/media/Kai", ("Tvdb", "1")));
    }

    [Fact]
    public void TwoItemsAtTheStoredPathAreAmbiguous()
    {
        var reference = Add("Kai", "/media/Kai", ("Tvdb", "1")).ToRef();
        _library.Items.Clear();
        Add("A", "/media/Kai", ("Tvdb", "1"));
        Add("B", "/media/Kai", ("Tvdb", "1"));
        AssertAmbiguous(reference, 2);
    }

    [Fact]
    public void ContradictingItemAtTheStoredPathIsAmbiguousAndNoCopyIsChosen()
    {
        var reference = Add("Kai", "/media/Kai", ("Tvdb", "1"), ("Tmdb", "2")).ToRef();
        _library.Items.Clear();
        Add("Changed", "/media/Kai", ("Tvdb", "1"), ("Tmdb", "3"));
        Add("Copy", "/media/other/Kai", ("Tvdb", "1"), ("Tmdb", "2"));
        AssertAmbiguous(reference, 2);
    }

    /// <summary>L-5: the cached ID alone does not prove the location.</summary>
    [Fact]
    public void CachedItemAtADifferentPathIsNotTrusted()
    {
        var item = Add("Kai", "/media/Kai", ("Tvdb", "1"));
        var reference = item.ToRef();
        var moved = item with { Path = "/media/kai" };
        _library.Items[0] = moved;
        AssertNeedsApproval(reference, moved);
    }

    [Fact]
    public void CachedItemAtADifferentPathLosesToTheItemAtTheStoredPath()
    {
        var item = Add("Kai", "/media/Kai", ("Tvdb", "1"));
        var reference = item.ToRef();
        _library.Items[0] = item with { Path = "/media/elsewhere/Kai" };
        AssertResolves(reference, Add("Kai", "/media/Kai", ("Tvdb", "1")));
    }

    [Theory]
    [InlineData("/media/kai")]
    [InlineData("/media/Kai/")]
    [InlineData(null)]
    public void AnyOtherPathNeedsApproval(string? storedPath)
    {
        var item = Add("Kai", "/media/Kai", ("Tvdb", "1"));
        AssertNeedsApproval(item.ToRef() with { LastItemId = Guid.NewGuid(), Path = storedPath }, item);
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
    public void RejectedCachedIdFallsThroughToProviderIdsWithoutSubstituting()
    {
        var item = Add("Kai", ids: ("Tvdb", "1"));
        var reference = item.ToRef();
        _library.Items[0] = item with { ProviderIds = new Dictionary<string, string> { ["Tvdb"] = "999" } };
        AssertNeedsApproval(reference, Add("Kai moved", ids: ("Tvdb", "1")));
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
