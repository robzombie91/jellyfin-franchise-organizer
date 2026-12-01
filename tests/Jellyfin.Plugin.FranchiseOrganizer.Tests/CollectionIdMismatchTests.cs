using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Review finding L-1: Jellyfin creates a collection under another ID than planned.</summary>
public sealed class CollectionIdMismatchTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private async Task<(Guid Id, CollectionState Unrelated)> Setup()
    {
        var unrelated = _w.Collections.Put("Dragon Ball", null, true, Guid.NewGuid());
        var created = await _w.Create("Dragon Ball", _w.Series("Kai", "1"));
        return (created.Document.Id, unrelated);
    }

    private int Errors => _w.ProjectorLog.Entries.Count(e => e.Level == LogLevel.Error && e.Message.Contains("not the planned", StringComparison.Ordinal));

    [Fact]
    public async Task MatchingIdLogsNothing()
    {
        var (id, _) = await Setup();
        await _w.Projector.SyncAsync(id);
        Assert.Equal(0, Errors);
    }

    [Fact]
    public async Task MismatchIsLoggedAndTheRealIdRecorded()
    {
        var (id, unrelated) = await Setup();
        var actual = Guid.NewGuid();
        _w.Collections.ActualId = actual;

        Assert.Equal(ProjectionStatus.InSync, (await _w.Projector.SyncAsync(id)).Status);

        Assert.Equal(1, Errors);
        Assert.Equal(actual, (await _w.Store.GetAsync(id))!.Document.CollectionId);
        Assert.Equal(unrelated, _w.Collections.Sets[unrelated.Id]);
    }

    [Fact]
    public async Task MismatchWithInterruptionIsAConflictAndModifiesNothing()
    {
        var (id, unrelated) = await Setup();
        var actual = Guid.NewGuid();
        _w.Collections.ActualId = actual;
        _w.Collections.CrashAfterCreate = true;
        await _w.Projector.SyncAsync(id);
        _w.Collections.CrashAfterCreate = false;
        var orphan = _w.Collections.Sets[actual];
        _w.Collections.Writes.Clear();

        var result = await _w.Projector.SyncAsync(id);

        Assert.Equal(ProjectionStatus.Conflict, result.Status);
        Assert.Empty(_w.Collections.Writes);
        Assert.Equal(orphan, _w.Collections.Sets[actual]);
        Assert.Equal(unrelated, _w.Collections.Sets[unrelated.Id]);
    }

    [Fact]
    public async Task AnUnmarkedCollectionReturnedByCreationIsNeverRecordedOrModified()
    {
        var (id, unrelated) = await Setup();
        _w.Collections.ReturnExisting = unrelated.Id;

        var result = await _w.Projector.SyncAsync(id);

        Assert.Equal(ProjectionStatus.Failed, result.Status);
        Assert.NotEqual(unrelated.Id, (await _w.Store.GetAsync(id))!.Document.CollectionId);
        Assert.Equal(["create"], _w.Collections.Writes);
        Assert.Equal(unrelated, _w.Collections.Sets[unrelated.Id]);
        await _w.Projector.DeleteAsync(id, (await _w.Store.GetAsync(id))!.ETag, true);
        Assert.Equal(unrelated, _w.Collections.Sets[unrelated.Id]);
    }
}
