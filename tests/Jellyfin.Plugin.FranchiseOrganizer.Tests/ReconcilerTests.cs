using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

public sealed class ReconcilerTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private async Task<(Guid Id, Library.MediaItem Kai, Library.MediaItem Super)> Franchise(string name = "Dragon Ball", string key = "a")
    {
        var kai = _w.Series("Kai " + key, key + "1");
        var super = _w.Series("Super " + key, key + "2");
        return ((await _w.Create(name, kai, super)).Document.Id, kai, super);
    }

    private IReadOnlyList<Guid> Members => Assert.Single(_w.Collections.Sets.Values).MemberIds;

    private async Task<FranchiseState> Reconcile() => Assert.Single((await _w.Reconciler.RunAsync()).Franchises);

    /// <summary>Production log: ObjectDisposedException when Jellyfin stopped during a run (PRODUCTION_UPGRADE.md).</summary>
    [Fact]
    public async Task DisposingDuringARunRaisesNothingAndLaterRunsAreCancelled()
    {
        await Franchise();
        var release = new TaskCompletionSource();
        _w.Collections.HoldAdd = release;
        var run = _w.Reconciler.RunAsync();
        await _w.Collections.AddStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _w.Reconciler.Dispose();
        release.SetResult();
        // The run in flight ends by cancellation between franchises or completes; it must never throw ObjectDisposedException.
        var outcome = await Record.ExceptionAsync(() => run);
        Assert.True(outcome is null or OperationCanceledException, outcome?.ToString());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _w.Reconciler.RunAsync());
        _w.Reconciler.Dispose(); // idempotent
    }

    [Fact]
    public async Task RepeatedRunsWriteNothingAndRunNoSearches()
    {
        var (id, _, _) = await Franchise();
        await _w.Reconciler.RunAsync();
        var etag = (await _w.Store.GetAsync(id))!.ETag;
        _w.Collections.Writes.Clear();
        var searches = (_w.Library.Searches, _w.Collections.MarkerSearches);

        for (var i = 0; i < 5; i++)
        {
            var state = await Reconcile();
            Assert.Equal((ProjectionStatus.InSync, 0), (state.Status, state.Writes));
        }

        Assert.Empty(_w.Collections.Writes);
        Assert.Equal(searches, (_w.Library.Searches, _w.Collections.MarkerSearches));
        Assert.Equal(etag, (await _w.Store.GetAsync(id))!.ETag);
    }

    /// <summary>SG-9.</summary>
    [Fact]
    public async Task CopyIsNotProjectedUntilApprovedAndTheOriginalRecoversByItself()
    {
        var (id, kai, super) = await Franchise();
        var copy = _w.Library.Add("Super copy", ids: ("Tvdb", "a2"));
        await _w.Reconciler.RunAsync();
        var etag = (await _w.Store.GetAsync(id))!.ETag;
        var set = _w.Collections.Sets.Values.Single();
        _w.Library.Items.Remove(super);
        _w.Collections.Sets[set.Id] = set with { MemberIds = [kai.Id] }; // Jellyfin drops the link (I5).
        _w.Collections.Writes.Clear();

        await _w.Reconciler.RunAsync();
        using var restarted = _w.NewReconciler();
        var state = Assert.Single((await restarted.RunAsync()).Franchises);

        Assert.Equal(UnresolvedReason.ReplacementCandidate, Assert.Single(state.Unresolved).Reason);
        Assert.Empty(_w.Collections.Writes);
        Assert.Equal([kai.Id], Members);
        Assert.Equal(etag, (await _w.Store.GetAsync(id))!.ETag);

        _w.Library.Items.Add(super);
        Assert.Equal(ProjectionStatus.InSync, (await Reconcile()).Status);
        Assert.Equal([kai.Id, super.Id], Members);
        Assert.DoesNotContain(copy.Id, Members);
    }

    [Fact]
    public async Task ApprovedReplacementIsKeptEvenWhenTheOriginalReturns()
    {
        var (id, kai, super) = await Franchise();
        var copy = _w.Library.Add("Super copy", ids: ("Tvdb", "a2"));
        await _w.Reconciler.RunAsync();
        _w.Library.Items.Remove(super);
        await _w.Reconciler.RunAsync();
        var current = (await _w.Store.GetAsync(id))!;

        // Approval is an ordinary version-checked edit that re-points the source.
        await _w.Store.UpdateAsync(id, current.ETag, d => _w.Editor.Apply(
            d, d.Name, [new SourceInput(d.Sources[0].Id, null), new SourceInput(d.Sources[1].Id, copy.Id)], _ => true));
        Assert.Equal(ProjectionStatus.InSync, (await Reconcile()).Status);
        _w.Library.Items.Add(super);
        await _w.Reconciler.RunAsync();

        Assert.Equal([kai.Id, copy.Id], Members);
        var after = (await _w.Store.GetAsync(id))!.Document;
        Assert.Equal(current.Document.Sources[1].Id, after.Sources[1].Id);
        Assert.Equal(copy.Path, after.Sources[1].Ref.Path);
    }

    [Fact]
    public async Task ChangedItemIdAtTheSamePathIsRecoveredWithoutRewritingTheReference()
    {
        var (id, kai, super) = await Franchise();
        await _w.Reconciler.RunAsync();
        var etag = (await _w.Store.GetAsync(id))!.ETag;

        // New ID at the same path; Jellyfin drops the old collection link (I5).
        _w.Library.Items.Remove(super);
        var renamed = _w.Library.Add("Super", path: super.Path, ids: ("Tvdb", "a2"));
        var set = _w.Collections.Sets.Values.Single();
        _w.Collections.Sets[set.Id] = set with { MemberIds = [kai.Id] };

        Assert.Equal(ProjectionStatus.InSync, (await Reconcile()).Status);

        Assert.Equal([kai.Id, renamed.Id], Members);
        Assert.Equal(etag, (await _w.Store.GetAsync(id))!.ETag);
    }

    [Theory]
    [InlineData(LocationState.Available, UnresolvedReason.Missing)]
    [InlineData(LocationState.Unavailable, UnresolvedReason.LocationUnavailable)]
    public async Task AbsentMediaIsDiagnosedKeptAndRestored(LocationState location, UnresolvedReason reason)
    {
        var (id, kai, super) = await Franchise();
        await _w.Reconciler.RunAsync();
        _w.Library.Items.Remove(super);
        _w.Library.Location = location;

        var first = Assert.Single((await Reconcile()).Unresolved);
        Assert.Equal(reason, first.Reason);
        Assert.Equal([kai.Id, super.Id], Members); // Nothing removed by the plugin.

        // "Since" survives further runs and a restart.
        using var restarted = _w.NewReconciler();
        Assert.Equal(first.Since, Assert.Single(restarted.LastReport!.Franchises[0].Unresolved).Since);
        Assert.Equal(first.Since, Assert.Single((await restarted.RunAsync()).Franchises[0].Unresolved).Since);
        Assert.Equal(2, (await _w.Store.GetAsync(id))!.Document.Sources.Count);

        _w.Library.Items.Add(super);
        _w.Library.Location = LocationState.Available;
        var restored = await Reconcile();
        Assert.Equal(ProjectionStatus.InSync, restored.Status);
        Assert.Empty(restored.Unresolved);
    }

    [Fact]
    public async Task AmbiguityIsNeverResolvedByReconciliation()
    {
        var (_, kai, super) = await Franchise();
        await _w.Reconciler.RunAsync();
        _w.Library.Items.Remove(super);
        _w.Library.Add("Copy A", ids: ("Tvdb", "a2"));
        _w.Library.Add("Copy B", ids: ("Tvdb", "a2"));

        await _w.Reconciler.RunAsync();
        var state = await Reconcile();

        Assert.Equal(UnresolvedReason.Ambiguous, Assert.Single(state.Unresolved).Reason);
        Assert.Equal([kai.Id, super.Id], Members);
    }

    [Fact]
    public async Task UnownedCollectionIsNeverWritten()
    {
        var (id, _, _) = await Franchise();
        await _w.Reconciler.RunAsync();
        var set = _w.Collections.Sets.Values.Single();
        var foreign = _w.Collections.Sets[set.Id] = set with { Marker = null, MemberIds = [Guid.NewGuid()], Name = "Mine now" };
        _w.Collections.Writes.Clear();

        await _w.Reconciler.RunAsync();

        Assert.Equal(ProjectionStatus.Conflict, (await Reconcile()).Status);
        Assert.Empty(_w.Collections.Writes);
        Assert.Equal(foreign, _w.Collections.Sets[set.Id]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InterruptedCreationConvergesToOneOwnedCollection(bool afterCreate)
    {
        var (id, _, _) = await Franchise();
        if (afterCreate) { _w.Collections.CrashAfterCreate = true; } else { _w.Collections.FailCreate = true; }

        Assert.Equal(ProjectionStatus.Failed, (await Reconcile()).Status);
        _w.Collections.CrashAfterCreate = _w.Collections.FailCreate = false;
        var state = await Reconcile();

        Assert.Equal(ProjectionStatus.InSync, state.Status);
        var set = Assert.Single(_w.Collections.Sets.Values);
        Assert.Equal(set.Id, (await _w.Store.GetAsync(id))!.Document.CollectionId);
    }

    [Fact]
    public async Task RenameBetweenInterruptionAndRetryStillConverges()
    {
        var (id, _, _) = await Franchise();
        _w.Collections.FailCreate = true;
        await _w.Reconciler.RunAsync();
        var stored = (await _w.Store.GetAsync(id))!;
        await _w.Store.UpdateAsync(id, stored.ETag, d => d with { Name = "New name" });
        _w.Collections.FailCreate = false;

        Assert.Equal(ProjectionStatus.InSync, (await Reconcile()).Status);
        Assert.Equal("New name", Assert.Single(_w.Collections.Sets.Values).Name);
    }

    [Fact]
    public async Task OneFailingFranchiseDoesNotStopTheOthers()
    {
        var (good, _, _) = await Franchise("B good", "b");
        var (bad, _, _) = await Franchise("A bad", "c");
        _w.Collections.Put("orphan", CollectionProjector.MarkerFor(bad));
        var unreadable = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(_w.Root, "franchises"));
        File.WriteAllText(_w.MainFile(unreadable), "garbage");

        var report = await _w.Reconciler.RunAsync();

        Assert.Equal([(bad, ProjectionStatus.Conflict), (good, ProjectionStatus.InSync)], report.Franchises.Select(f => (f.Id, f.Status)));
        Assert.Equal([unreadable], report.Unreadable);
    }

    [Fact]
    public async Task RunsNeverOverlapAndWaitingRequestsShareOneRun()
    {
        await Franchise();
        var runs = 0;
        _w.Reconciler.Completed += (_, _) => Interlocked.Increment(ref runs);
        var hold = _w.Collections.HoldAdd = new TaskCompletionSource();
        var first = _w.Reconciler.RunAsync();
        await _w.Collections.AddStarted.Task;
        var waiting = Enumerable.Range(0, 10).Select(_ => _w.Reconciler.RunAsync()).ToList();
        Assert.All(waiting, t => Assert.False(t.IsCompleted));
        _w.Collections.HoldAdd = null;
        hold.SetResult();

        await first;
        var reports = await Task.WhenAll(waiting);

        Assert.Single(reports.Distinct());
        Assert.NotSame(await first, reports[0]);
        Assert.Equal(1, _w.Collections.Writes.Count(w => w == "add"));
    }

    [Fact]
    public async Task UserEditDuringReconciliationIsNotOverwritten()
    {
        var (id, kai, _) = await Franchise();
        var hold = _w.Collections.HoldAdd = new TaskCompletionSource();
        var run = _w.Reconciler.RunAsync();
        await _w.Collections.AddStarted.Task;

        var current = (await _w.Store.GetAsync(id))!;
        await _w.Store.UpdateAsync(id, current.ETag, d => _w.Editor.Apply(d, "Edited", [new SourceInput(d.Sources[0].Id, null)], _ => true));
        var sync = _w.Projector.SyncAsync(id); // Queued behind the run, as an API edit would be.
        _w.Collections.HoldAdd = null;
        hold.SetResult();
        await run;
        await sync;

        var after = (await _w.Store.GetAsync(id))!.Document;
        Assert.Equal("Edited", after.Name);
        Assert.Single(after.Sources);
        Assert.Equal("Edited", Assert.Single(_w.Collections.Sets.Values).Name);
        Assert.Equal([kai.Id], Members);
    }

    /// <summary>M-3: a sync that read the franchise before an edit projects the edit itself, without waiting for the next sync.</summary>
    [Fact]
    public async Task EditDuringASyncIsProjectedByThatSync()
    {
        var (id, kai, _) = await Franchise();
        var hold = _w.Collections.HoldAdd = new TaskCompletionSource();
        var run = _w.Reconciler.RunAsync();
        await _w.Collections.AddStarted.Task;

        var current = (await _w.Store.GetAsync(id))!;
        await _w.Store.UpdateAsync(id, current.ETag, d => _w.Editor.Apply(d, "Edited", [new SourceInput(d.Sources[0].Id, null)], _ => true));
        _w.Collections.HoldAdd = null;
        hold.SetResult();
        await run; // no sync of its own for the edit

        Assert.Equal("Edited", Assert.Single(_w.Collections.Sets.Values).Name);
        Assert.Equal([kai.Id], Members);
    }

    [Fact]
    public async Task CancelledRunDoesNotSatisfyLaterRequests()
    {
        await Franchise();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _w.Reconciler.RunAsync(cancelled.Token));
        Assert.Equal(ProjectionStatus.InSync, (await Reconcile()).Status);
    }

    [Fact]
    public async Task CorruptStatusFileIsIgnored()
    {
        File.WriteAllText(Path.Combine(_w.Root, "status.json"), "{\"franchises\":[null]}");
        using var reconciler = _w.NewReconciler();
        Assert.Null(reconciler.LastReport);
        await reconciler.RunAsync();
    }

    [Fact]
    public async Task CleanupRemovesOnlyOwnedCollectionsAndStaysSuspendedUntilResume()
    {
        var (owned, _, _) = await Franchise("Owned", "d");
        var (taken, _, _) = await Franchise("Taken", "e");
        await _w.Reconciler.RunAsync();
        var takenId = (await _w.Store.GetAsync(taken))!.Document.CollectionId!.Value;
        _w.Collections.Sets[takenId] = _w.Collections.Sets[takenId] with { Marker = null };
        var mine = _w.Collections.Put("User's own", null);

        var results = await _w.Projector.CleanupAsync();

        Assert.Equal(CleanupOutcome.Removed, results.Single(r => r.FranchiseId == owned).Outcome);
        Assert.Equal(CleanupOutcome.NotOwned, results.Single(r => r.FranchiseId == taken).Outcome);
        Assert.Equal(new[] { takenId, mine.Id }.Order(), _w.Collections.Sets.Keys.Order());
        Assert.True(new ProjectionSwitch(_w.Root).IsSuspended);
        _w.Collections.Writes.Clear();
        Assert.All((await _w.Reconciler.RunAsync()).Franchises, f => Assert.Equal(ProjectionStatus.Suspended, f.Status));
        Assert.Empty(_w.Collections.Writes);
        Assert.Equal(2, (await _w.Store.ListAsync()).Count);

        await _w.Projector.ResumeAsync();
        var after = await _w.Reconciler.RunAsync();
        Assert.Equal(ProjectionStatus.InSync, after.Franchises.Single(f => f.Id == owned).Status);
        Assert.Equal(ProjectionStatus.Conflict, after.Franchises.Single(f => f.Id == taken).Status);
    }

    [Fact]
    public async Task PermanentWriteFailureSchedulesOnlyAFewVerifications()
    {
        await Franchise();
        _w.Collections.FailCreate = true;
        var runs = 0;
        _w.Reconciler.Completed += (_, _) => Interlocked.Increment(ref runs);
        using var scheduler = new ReconcileScheduler(
            _w.Reconciler, _w.Projector, () => false, () => TimeSpan.FromMilliseconds(10), NullLogger<ReconcileScheduler>.Instance);

        await _w.Reconciler.RunAsync();
        // Wait for the verifications (a busy machine can be slow to run them), then make sure no more follow.
        var expected = 1 + ReconcileScheduler.MaxVerifications;
        for (var waited = 0; Volatile.Read(ref runs) < expected && waited < 5000; waited += 20) { await Task.Delay(20); }
        await Task.Delay(300);

        Assert.Equal(expected, Volatile.Read(ref runs));
    }

    [Fact]
    public async Task LostWriteIsRepairedByTheScheduledVerification()
    {
        var (_, kai, super) = await Franchise();
        using var scheduler = new ReconcileScheduler(
            _w.Reconciler, _w.Projector, () => false, () => TimeSpan.FromMilliseconds(20), NullLogger<ReconcileScheduler>.Instance);
        await _w.Reconciler.RunAsync();
        // Lost after the read-back verification, as a concurrent library scan can do (C6).
        var set = _w.Collections.Sets.Values.Single();
        _w.Collections.Sets[set.Id] = set with { MemberIds = [] };

        // Waits for the repair instead of a fixed time, which a busy machine can overrun.
        for (var waited = 0; waited < 10_000 && !Members.SequenceEqual([kai.Id, super.Id]); waited += 25) { await Task.Delay(25); }

        Assert.Equal([kai.Id, super.Id], Members);
    }
}

public sealed class DebouncerTests
{
    private int _runs;

    private Debouncer Create(Func<bool> busy, int milliseconds) => new(
        () => { Interlocked.Increment(ref _runs); return Task.CompletedTask; },
        busy,
        () => TimeSpan.FromMilliseconds(milliseconds),
        NullLogger.Instance);

    [Fact]
    public async Task BurstRunsOnce()
    {
        using var debouncer = Create(() => false, 100);
        for (var i = 0; i < 20; i++) { debouncer.Trigger(); }
        await Task.Delay(500);
        Assert.Equal(1, _runs);
    }

    [Fact]
    public async Task WaitsWhileBusy()
    {
        var busy = true;
        using var debouncer = Create(() => Volatile.Read(ref busy), 20);
        debouncer.Trigger();
        await Task.Delay(200);
        Assert.Equal(0, _runs);
        Volatile.Write(ref busy, false);
        await Task.Delay(200);
        Assert.Equal(1, _runs);
    }

    [Fact]
    public async Task ContinuousTriggersCannotPostponeForever()
    {
        using var debouncer = Create(() => false, 100);
        for (var i = 0; i < 40; i++)
        {
            debouncer.Trigger();
            await Task.Delay(25);
        }

        Assert.True(_runs >= 1);
    }
}
