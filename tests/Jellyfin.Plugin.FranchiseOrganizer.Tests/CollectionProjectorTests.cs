using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>SG-4 and SG-8.</summary>
public sealed class CollectionProjectorTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private async Task<(StoredFranchise Franchise, Guid[] Items)> Synced()
    {
        var kai = _w.Series("Kai", "1");
        var super = _w.Series("Super", "2");
        var created = await _w.Create("Dragon Ball", kai, super);
        Assert.Equal(ProjectionStatus.InSync, (await _w.Projector.SyncAsync(created.Document.Id)).Status);
        return ((await _w.Store.GetAsync(created.Document.Id))!, [kai.Id, super.Id]);
    }

    private async Task<StoredFranchise> Record(StoredFranchise franchise, Guid collectionId)
        => await _w.Store.SetCollectionIdAsync(franchise.Document.Id, collectionId);

    [Fact]
    public async Task CreatesExactlyOneMarkedCollectionEvenWithSeveralViews()
    {
        var draft = _w.Draft("Dragon Ball", _w.Series("Kai", "1"), _w.Series("Super", "2"));
        var second = draft.Views[0] with { Id = Guid.NewGuid(), Name = "Broadcast", Presentation = Presentation.Flat };
        await _w.Store.CreateAsync(draft with { Views = [draft.Views[0], second] });

        await _w.Projector.SyncAsync(draft.Id);
        await _w.Projector.SyncAsync(draft.Id);

        var set = Assert.Single(_w.Collections.Sets.Values);
        Assert.Equal(CollectionProjector.MarkerFor(draft.Id), set.Marker);
        Assert.Equal(draft.Sources.Select(s => s.Ref.LastItemId), set.MemberIds);
        Assert.Equal(set.Id, (await _w.Store.GetAsync(draft.Id))!.Document.CollectionId);
        Assert.Equal(["create", "add"], _w.Collections.Writes);
    }

    [Fact]
    public async Task ConcurrentSyncsStillCreateOneCollection()
    {
        var created = await _w.Create("Dragon Ball", _w.Series("Kai", "1"));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _w.Projector.SyncAsync(created.Document.Id))));
        Assert.Single(_w.Collections.Sets);
    }

    [Fact]
    public async Task UserCollectionWithTheSameNameIsIgnored()
    {
        var mine = _w.Collections.Put("Dragon Ball", null, true, Guid.NewGuid());

        await Synced();

        Assert.Equal(2, _w.Collections.Sets.Count);
        Assert.Equal(mine, _w.Collections.Sets[mine.Id]);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("someone-else", true)]
    [InlineData("own", false)]
    public async Task UnownedRecordedCollectionIsNeverModifiedOrDeleted(string? marker, bool managed)
    {
        var (franchise, _) = await Synced();
        var id = franchise.Document.Id;
        var foreign = _w.Collections.Put("Mine", marker == "own" ? CollectionProjector.MarkerFor(id) : marker, managed, Guid.NewGuid());
        franchise = await Record(franchise, foreign.Id);
        _w.Collections.Writes.Clear();

        Assert.Equal(ProjectionStatus.Conflict, (await _w.Projector.SyncAsync(id)).Status);
        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => _w.Projector.DeleteAsync(id, franchise.ETag, true));

        Assert.Equal(FranchiseError.Conflict, refusal.Error);
        Assert.Empty(_w.Collections.Writes);
        Assert.Equal(foreign, _w.Collections.Sets[foreign.Id]);
        Assert.NotNull(await _w.Store.GetAsync(id));
    }

    [Fact]
    public async Task MarkedCollectionThatIsNotTheRecordedOneBlocksCreation()
    {
        var created = await _w.Create("Dragon Ball", _w.Series("Kai", "1"));
        var orphan = _w.Collections.Put("Orphan", CollectionProjector.MarkerFor(created.Document.Id));

        var result = await _w.Projector.SyncAsync(created.Document.Id);

        Assert.Equal(ProjectionStatus.Conflict, result.Status);
        Assert.Empty(_w.Collections.Writes);
        Assert.Equal(orphan, _w.Collections.Sets[orphan.Id]);
    }

    [Fact]
    public async Task DeletedCollectionIsRecreated()
    {
        var (franchise, items) = await Synced();
        _w.Collections.Sets.Clear();

        Assert.Equal(ProjectionStatus.InSync, (await _w.Projector.SyncAsync(franchise.Document.Id)).Status);

        Assert.Equal(items, Assert.Single(_w.Collections.Sets.Values).MemberIds);
    }

    [Fact]
    public async Task RemovedSourceAndRenameAreProjected()
    {
        var (franchise, items) = await Synced();
        await _w.Store.UpdateAsync(franchise.Document.Id, franchise.ETag, d => _w.Editor.Apply(
            d, "Renamed", [new SourceInput(d.Sources[0].Id, null)], _ => true));

        Assert.Equal(ProjectionStatus.InSync, (await _w.Projector.SyncAsync(franchise.Document.Id)).Status);

        var set = Assert.Single(_w.Collections.Sets.Values);
        Assert.Equal("Renamed", set.Name);
        Assert.Equal([items[0]], set.MemberIds);
    }

    [Fact]
    public async Task NothingIsRemovedWhileASourceIsUnresolved()
    {
        var (franchise, items) = await Synced();
        _w.Library.Items.RemoveAt(1);

        var result = await _w.Projector.SyncAsync(franchise.Document.Id);

        Assert.Equal(ProjectionStatus.Partial, result.Status);
        Assert.Equal(items, Assert.Single(_w.Collections.Sets.Values).MemberIds);
        Assert.Equal(2, (await _w.Store.GetAsync(franchise.Document.Id))!.Document.Sources.Count);
    }

    [Theory]
    [InlineData(1, ProjectionStatus.InSync)]
    [InlineData(2, ProjectionStatus.Failed)]
    public async Task SilentlyIgnoredWriteIsVerifiedAndRetriedOnce(int ignored, ProjectionStatus expected)
    {
        _w.Collections.IgnoredAdds = ignored;
        var created = await _w.Create("Dragon Ball", _w.Series("Kai", "1"));
        Assert.Equal(expected, (await _w.Projector.SyncAsync(created.Document.Id)).Status);
    }

    [Fact]
    public async Task WriteFailureIsReportedAndTheFranchiseSurvives()
    {
        _w.Collections.FailCreate = true;
        var created = await _w.Create("Dragon Ball", _w.Series("Kai", "1"));

        var result = await _w.Projector.SyncAsync(created.Document.Id);

        Assert.Equal(ProjectionStatus.Failed, result.Status);
        Assert.Equal(1, result.Writes);
        var after = (await _w.Store.GetAsync(created.Document.Id))!;
        Assert.Equal(created.Document.Sources.Select(s => (s.Id, s.Ref.LastItemId)), after.Document.Sources.Select(s => (s.Id, s.Ref.LastItemId)));
        // The planned ID is recorded once; further failing attempts do not rewrite the file.
        await _w.Projector.SyncAsync(created.Document.Id);
        Assert.Equal(after.ETag, (await _w.Store.GetAsync(created.Document.Id))!.ETag);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task DeleteRemovesTheCollectionOnlyWhenAsked(bool deleteCollection, int remaining)
    {
        var (franchise, _) = await Synced();
        await _w.Projector.DeleteAsync(franchise.Document.Id, franchise.ETag, deleteCollection);
        Assert.Equal(remaining, _w.Collections.Sets.Count);
        Assert.Null(await _w.Store.GetAsync(franchise.Document.Id));
    }

    [Fact]
    public async Task StaleDeleteTouchesNothing()
    {
        var (franchise, _) = await Synced();
        await Assert.ThrowsAsync<FranchiseException>(() => _w.Projector.DeleteAsync(franchise.Document.Id, "\"r1-0\"", true));
        Assert.Single(_w.Collections.Sets);
    }
}
