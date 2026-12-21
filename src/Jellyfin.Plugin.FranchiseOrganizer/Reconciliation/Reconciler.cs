using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;

/// <summary>An unresolved source and when it was first seen that way.</summary>
/// <param name="SourceId">Source.</param>
/// <param name="Reason">Reason.</param>
/// <param name="Since">First reconciliation that found it unresolved.</param>
public sealed record UnresolvedState(Guid SourceId, UnresolvedReason Reason, DateTimeOffset Since);

/// <summary>State of one franchise after reconciliation.</summary>
/// <param name="Id">Franchise.</param>
/// <param name="Name">Name.</param>
/// <param name="Status">Projection status.</param>
/// <param name="Detail">Explanation.</param>
/// <param name="Writes">Collection writes in this run.</param>
/// <param name="Unresolved">Unresolved sources.</param>
public sealed record FranchiseState(Guid Id, string Name, ProjectionStatus Status, string? Detail, int Writes, IReadOnlyList<UnresolvedState> Unresolved);

/// <summary>Result of a reconciliation run.</summary>
/// <param name="CompletedAt">Completion time.</param>
/// <param name="Franchises">Franchise states.</param>
/// <param name="Unreadable">Franchises whose files cannot be read.</param>
public sealed record ReconcileReport(DateTimeOffset CompletedAt, IReadOnlyList<FranchiseState> Franchises, IReadOnlyList<Guid> Unreadable)
{
    /// <summary>Gets a value indicating whether nothing was written and nothing failed.</summary>
    public bool Quiet => Franchises.All(f => f.Writes == 0 && f.Status != ProjectionStatus.Failed);
}

/// <summary>
/// Re-resolves every franchise and re-projects it. It never writes franchise configuration, apart from the
/// projector recording a collection ID on the latest document. Runs never overlap.
/// </summary>
public sealed class Reconciler : IDisposable
{
    // Never disposed: a run still holding the gate releases it after shutdown began (D-036, W-shutdown). SemaphoreSlim
    // owns no unmanaged resource unless AvailableWaitHandle is used, which it is not.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly FranchiseStore _store;
    private readonly CollectionProjector _projector;
    private readonly string _statusPath;
    private readonly ILogger<Reconciler> _logger;
    private readonly Func<Guid, CancellationToken, Task<int>>? _artwork;
    private long _requested;
    private long _covered;
    private ReconcileReport? _last;

    /// <summary>Initializes a new instance of the <see cref="Reconciler"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="projector">Projector.</param>
    /// <param name="root">Plugin data directory.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="artwork">Gives a franchise's collection its franchise's artwork after it is projected; returns how many images changed.</param>
    public Reconciler(FranchiseStore store, CollectionProjector projector, string root, ILogger<Reconciler> logger, Func<Guid, CancellationToken, Task<int>>? artwork = null)
    {
        _artwork = artwork;
        _store = store;
        _projector = projector;
        _statusPath = Path.Combine(root, "status.json");
        _logger = logger;
        _last = ReadStatus();
    }

    /// <summary>Raised after each run.</summary>
    public event EventHandler<ReconcileReport>? Completed;

    /// <summary>Gets the most recent report, which survives restarts.</summary>
    public ReconcileReport? LastReport => _last;

    /// <summary>
    /// Reconciles all franchises. Requests made while a run is in progress share one following run.
    /// </summary>
    /// <param name="cancellationToken">Cancels between franchises. Disposing the reconciler cancels as well.</param>
    /// <returns>A report of a run that started after this call.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled or the reconciler is shutting down.</exception>
    public async Task<ReconcileReport> RunAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        var ticket = Interlocked.Increment(ref _requested);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        ReconcileReport report;
        try
        {
            if (_covered >= ticket)
            {
                return _last!;
            }

            var covers = Interlocked.Read(ref _requested);
            report = await RunOnceAsync(token).ConfigureAwait(false);
            _covered = covers;
        }
        finally
        {
            _gate.Release();
        }

        Completed?.Invoke(this, report);
        return report;
    }

    /// <inheritdoc />
    public void Dispose() => _shutdown.Cancel();

    private async Task<ReconcileReport> RunOnceAsync(CancellationToken cancellationToken)
    {
        var (franchises, unreadable) = await _store.ScanAsync().ConfigureAwait(false);
        var previous = _last?.Franchises.ToDictionary(f => f.Id) ?? [];
        var states = new List<FranchiseState>();
        var now = DateTimeOffset.UtcNow;
        foreach (var franchise in franchises)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = franchise.Document.Id;
            ProjectionResult result;
            try
            {
                result = await _projector.SyncAsync(id).ConfigureAwait(false);
            }
            catch (FranchiseException ex) when (ex.Error == FranchiseError.NotFound)
            {
                continue; // Deleted since it was listed.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Reconciliation of franchise {Id} failed", id);
                result = new ProjectionResult(ProjectionStatus.Failed, $"Reconciliation failed ({ex.GetType().Name}); see the server log.", 0, []);
            }

            if (_artwork is not null && result.Status is not (ProjectionStatus.Failed or ProjectionStatus.Conflict))
            {
                try
                {
                    var images = await _artwork(id, cancellationToken).ConfigureAwait(false);
                    if (images > 0) { _logger.LogInformation("Franchise {Id}: updated {Count} image(s) on its collection", id, images); }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Franchise {Id}: could not update its collection's artwork", id);
                }
            }

            var before = previous.GetValueOrDefault(id);
            var unresolved = result.Unresolved
                .Select(u => new UnresolvedState(u.SourceId, u.Reason, before?.Unresolved.FirstOrDefault(o => o.SourceId == u.SourceId)?.Since ?? now))
                .ToList();
            var state = new FranchiseState(id, franchise.Document.Name, result.Status, result.Detail, result.Writes, unresolved);
            LogChanges(before, state);
            states.Add(state);
        }

        var report = new ReconcileReport(now, states, unreadable);
        _last = report;
        WriteStatus(report);
        return report;
    }

    // Log when something changes, not on every run.
    private void LogChanges(FranchiseState? before, FranchiseState after)
    {
        foreach (var source in after.Unresolved.Where(u => before?.Unresolved.Any(o => o.SourceId == u.SourceId && o.Reason == u.Reason) != true))
        {
            _logger.LogWarning("Franchise {Id}: source {Source} is unresolved ({Reason}). Its reference is kept", after.Id, source.SourceId, source.Reason);
        }

        foreach (var source in before?.Unresolved.Where(o => after.Unresolved.All(u => u.SourceId != o.SourceId)) ?? [])
        {
            _logger.LogInformation("Franchise {Id}: source {Source} is no longer unresolved", after.Id, source.SourceId);
        }

        if (after.Status is ProjectionStatus.Conflict or ProjectionStatus.Failed or ProjectionStatus.LibraryScanRequired
            && before?.Status != after.Status)
        {
            _logger.LogWarning("Franchise {Id}: {Status}. {Detail}", after.Id, after.Status, after.Detail);
        }
    }

    // Diagnostics only: losing this file costs nothing but the "since" times.
    private void WriteStatus(ReconcileReport report)
    {
        try
        {
            FranchiseStore.WriteAtomic(_statusPath, JsonSerializer.SerializeToUtf8Bytes(report, FranchiseStore.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not write the reconciliation status");
        }
    }

    private ReconcileReport? ReadStatus()
    {
        try
        {
            if (!File.Exists(_statusPath))
            {
                return null;
            }

            var report = JsonSerializer.Deserialize<ReconcileReport>(File.ReadAllBytes(_statusPath), FranchiseStore.Json);
            return report?.Franchises is { } list && list.All(f => f?.Unresolved is not null) && report.Unreadable is not null ? report : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Ignoring an unreadable reconciliation status");
            return null;
        }
    }
}
