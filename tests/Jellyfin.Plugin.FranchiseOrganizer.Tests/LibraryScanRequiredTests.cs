using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Finding N-1: a correct collection that no library exposes.</summary>
public sealed class LibraryScanRequiredTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private async Task<(Guid Id, Guid[] Items)> Create()
    {
        var kai = _w.Series("Kai", "1");
        var super = _w.Series("Super", "2");
        return ((await _w.Create("Dragon Ball", kai, super)).Document.Id, [kai.Id, super.Id]);
    }

    [Fact]
    public async Task NewCollectionInAnUnregisteredLibraryIsFilledButNotReportedInSync()
    {
        var (id, items) = await Create();
        _w.Collections.LibraryUnregistered = true;

        var result = await _w.Projector.SyncAsync(id);

        Assert.Equal(ProjectionStatus.LibraryScanRequired, result.Status);
        Assert.Contains("Scan All Libraries", result.Detail);
        var set = Assert.Single(_w.Collections.Sets.Values);
        Assert.Equal(CollectionProjector.MarkerFor(id), set.Marker);
        Assert.Equal(items, set.MemberIds);
        Assert.Equal(set.Id, (await _w.Store.GetAsync(id))!.Document.CollectionId);
    }

    [Fact]
    public async Task NothingIsWrittenWhileWaitingAndTheStatusClearsByItself()
    {
        var (id, items) = await Create();
        await _w.Projector.SyncAsync(id);
        var etag = (await _w.Store.GetAsync(id))!.ETag;
        var set = Assert.Single(_w.Collections.Sets.Values);
        _w.Collections.LibraryUnregistered = true;
        _w.Collections.Writes.Clear();

        for (var i = 0; i < 3; i++)
        {
            var report = await _w.Reconciler.RunAsync();
            Assert.Equal(ProjectionStatus.LibraryScanRequired, Assert.Single(report.Franchises).Status);
            Assert.True(report.Quiet, "waiting for a scan must not schedule verification runs");
        }

        using var restarted = _w.NewReconciler();
        Assert.Equal(ProjectionStatus.LibraryScanRequired, restarted.LastReport!.Franchises[0].Status);
        _w.Collections.LibraryUnregistered = false; // The administrator's scan.
        var after = Assert.Single((await restarted.RunAsync()).Franchises);

        Assert.Equal((ProjectionStatus.InSync, (string?)null), (after.Status, after.Detail));
        Assert.Empty(_w.Collections.Writes);
        Assert.Equal(set.Id, Assert.Single(_w.Collections.Sets.Keys));
        Assert.Equal(items, _w.Collections.Sets[set.Id].MemberIds);
        Assert.Equal(etag, (await _w.Store.GetAsync(id))!.ETag);
    }

    [Fact]
    public async Task UnresolvedSourcesAreStillReported()
    {
        var (id, _) = await Create();
        await _w.Projector.SyncAsync(id);
        _w.Library.Items.RemoveAt(1);
        _w.Collections.LibraryUnregistered = true;

        var result = await _w.Projector.SyncAsync(id);

        Assert.Equal(ProjectionStatus.LibraryScanRequired, result.Status);
        Assert.Single(result.Unresolved);
        Assert.Contains("unresolved", result.Detail);
    }

    [Fact]
    public async Task OwnershipConflictTakesPrecedence()
    {
        var (id, _) = await Create();
        await _w.Projector.SyncAsync(id);
        var set = Assert.Single(_w.Collections.Sets.Values);
        _w.Collections.Sets[set.Id] = set with { Marker = null };
        _w.Collections.LibraryUnregistered = true;

        Assert.Equal(ProjectionStatus.Conflict, (await _w.Projector.SyncAsync(id)).Status);
    }

    [Fact]
    public async Task NoVerificationIsRequestedForAnUnchangedHiddenCollection()
    {
        var (id, _) = await Create();
        await _w.Projector.SyncAsync(id);
        _w.Collections.LibraryUnregistered = true;
        var requests = 0;
        _w.Projector.NeedsVerification += (_, _) => requests++;

        await _w.Projector.SyncAsync(id);

        Assert.Equal(0, requests);
    }
}
