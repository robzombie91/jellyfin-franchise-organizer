using System.Diagnostics;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Review finding M-2: storage that never answers.</summary>
public sealed class LocationProbeTests : IDisposable
{
    private readonly World _w = new();
    private readonly ManualResetEventSlim _release = new();

    public void Dispose()
    {
        _release.Set(); // Free any thread still "stuck".
        _w.Dispose();
    }

    private LocationProbe Probe(int milliseconds) => new(_w.Library, TimeSpan.FromMilliseconds(milliseconds), NullLogger<LocationProbe>.Instance);

    private void Hang(string location) => _w.Library.Hung[location] = _release;

    private static async Task<T> Within<T>(Task<T> task, int seconds = 5) => await task.WaitAsync(TimeSpan.FromSeconds(seconds));

    [Fact]
    public async Task ReadableAndUnreadableLocationsAreReported()
    {
        var probe = Probe(2000);
        Assert.Equal(LocationState.Available, await probe.CheckAsync("/mnt/a/show"));
        _w.Library.Location = LocationState.Unavailable;
        Assert.Equal(LocationState.Unavailable, await probe.CheckAsync("/mnt/a/show"));
    }

    [Fact]
    public async Task HungLocationTimesOutAndIsCheckedOnlyOnce()
    {
        Hang("/mnt/a");
        var probe = Probe(100);

        var first = await Within(Task.WhenAll(Enumerable.Range(0, 50).Select(_ => probe.CheckAsync("/mnt/a/show"))));
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 200; i++)
        {
            Assert.Equal(LocationState.Unavailable, await probe.CheckAsync("/mnt/a/show"));
        }

        Assert.All(first, s => Assert.Equal(LocationState.Unavailable, s));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), "an overrun check must not be waited for again");
        Assert.Equal(1, _w.Library.Checks);
    }

    [Fact]
    public async Task StuckChecksAreCappedAcrossLocations()
    {
        var probe = Probe(100);
        for (var i = 0; i < 20; i++) { Hang($"/mnt/{i}"); }

        var states = await Within(Task.WhenAll(Enumerable.Range(0, 20).Select(i => probe.CheckAsync($"/mnt/{i}/show"))));

        Assert.All(states, s => Assert.Equal(LocationState.Unavailable, s));
        await Task.Delay(100);
        Assert.Equal(LocationProbe.MaxOutstanding, _w.Library.Checks);
    }

    [Fact]
    public async Task ChecksResumeOnceStorageAnswersAgain()
    {
        Hang("/mnt/a");
        var probe = Probe(50);
        Assert.Equal(LocationState.Unavailable, await probe.CheckAsync("/mnt/a/show"));

        _release.Set();
        await Task.Delay(200);

        Assert.Equal(LocationState.Available, await probe.CheckAsync("/mnt/a/show"));
        Assert.Equal(2, _w.Library.Checks);
    }

    [Fact]
    public async Task ReconciliationFinishesAndKeepsReferencesWhenStorageHangs()
    {
        var kai = _w.Series("Kai", "1");
        var super = _w.Series("Super", "2");
        var created = await _w.Create("Dragon Ball", kai, super);
        await _w.Projector.SyncAsync(created.Document.Id);
        var before = (await _w.Store.GetAsync(created.Document.Id))!;
        _w.Library.Items.Remove(super);
        Hang("/media");
        using var projector = _w.NewProjector(Probe(100));
        using var reconciler = new Reconciler(_w.Store, projector, _w.Root, NullLogger<Reconciler>.Instance);

        for (var i = 0; i < 3; i++)
        {
            var state = Assert.Single((await Within(reconciler.RunAsync())).Franchises);
            Assert.Equal(UnresolvedReason.LocationUnavailable, Assert.Single(state.Unresolved).Reason);
            Assert.Equal(ProjectionStatus.Partial, state.Status);
        }

        Assert.Equal(before.ETag, (await _w.Store.GetAsync(created.Document.Id))!.ETag);
        Assert.Equal([kai.Id, super.Id], Assert.Single(_w.Collections.Sets.Values).MemberIds);
        Assert.Equal(1, _w.Library.Checks);
    }

    [Fact]
    public async Task AdministrativeOperationsProceedWhileACheckIsStalled()
    {
        var gone = _w.Series("Gone", "1");
        var stalled = await _w.Create("Stalled", gone);
        var other = await _w.Create("Other", _w.Series("Kai", "2"));
        var doomed = await _w.Create("Doomed", _w.Series("Super", "3"));
        _w.Library.Items.Remove(gone);
        Hang("/media");
        using var projector = _w.NewProjector(Probe(60_000));

        var pending = projector.SyncAsync(stalled.Document.Id);
        while (_w.Library.Checks == 0) { await Task.Delay(10); }

        // Sync, edit, delete and cleanup all need the collection lock.
        Assert.Equal(ProjectionStatus.InSync, (await Within(projector.SyncAsync(other.Document.Id))).Status);
        var current = (await _w.Store.GetAsync(other.Document.Id))!;
        await Within(_w.Store.UpdateAsync(other.Document.Id, current.ETag, d => d with { Name = "Edited" }));
        await Within(projector.SyncAsync(other.Document.Id));
        await projector.DeleteAsync(doomed.Document.Id, doomed.ETag, true).WaitAsync(TimeSpan.FromSeconds(5));
        await Within(projector.CleanupAsync());
        Assert.False(pending.IsCompleted);

        _release.Set();
        Assert.Equal(UnresolvedReason.Missing, Assert.Single((await Within(pending)).Unresolved).Reason);
    }
}
