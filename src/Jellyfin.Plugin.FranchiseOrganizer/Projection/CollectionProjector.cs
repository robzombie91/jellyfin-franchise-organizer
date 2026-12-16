using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Projection;

/// <summary>Outcome of a projection.</summary>
public enum ProjectionStatus
{
    /// <summary>The BoxSet matches the resolved sources.</summary>
    InSync,

    /// <summary>Some sources are unresolved. Resolved ones were added and nothing was removed.</summary>
    Partial,

    /// <summary>Ownership could not be established, so nothing was modified.</summary>
    Conflict,

    /// <summary>A write failed or could not be verified. It is retried by reconciliation.</summary>
    Failed,

    /// <summary>Projection is suspended after uninstall cleanup.</summary>
    Suspended,

    /// <summary>
    /// The BoxSet is correct, but no registered library contains it, so it is not shown (finding N-1). A
    /// library scan by an administrator is needed; the plugin does not start one.
    /// </summary>
    LibraryScanRequired
}

/// <summary>Why a source is unresolved.</summary>
public enum UnresolvedReason
{
    /// <summary>No verifiable item. The media may have been removed.</summary>
    Missing,

    /// <summary>The library location is not readable; the media is probably only temporarily gone.</summary>
    LocationUnavailable,

    /// <summary>Several candidates, or conflicting provider IDs. An administrator must choose.</summary>
    Ambiguous,

    /// <summary>The same work was found at another path. An administrator must approve it.</summary>
    ReplacementCandidate
}

/// <summary>A source that does not resolve.</summary>
/// <param name="SourceId">Source.</param>
/// <param name="Reason">Reason.</param>
public sealed record UnresolvedSource(Guid SourceId, UnresolvedReason Reason);

/// <summary>Result of a projection.</summary>
/// <param name="Status">Status.</param>
/// <param name="Detail">Explanation for administrators. Contains no media titles or paths.</param>
/// <param name="Writes">Number of collection writes attempted.</param>
/// <param name="Unresolved">Unresolved sources.</param>
public sealed record ProjectionResult(ProjectionStatus Status, string? Detail, int Writes, IReadOnlyList<UnresolvedSource> Unresolved);

/// <summary>What cleanup did with one franchise's collection.</summary>
public enum CleanupOutcome
{
    /// <summary>The owned collection was deleted.</summary>
    Removed,

    /// <summary>There was no collection.</summary>
    NothingToRemove,

    /// <summary>A related collection exists but ownership is not established, so it was kept.</summary>
    NotOwned,

    /// <summary>Deletion failed.</summary>
    Failed
}

/// <summary>Cleanup result for one franchise.</summary>
/// <param name="FranchiseId">Franchise.</param>
/// <param name="Outcome">Outcome.</param>
public sealed record CleanupResult(Guid FranchiseId, CleanupOutcome Outcome);

/// <summary>
/// Projects each franchise into exactly one BoxSet that it owns (D-002, D-013, D-017). The only component
/// that writes to collections; one operation runs at a time, each against the latest stored document.
/// </summary>
public sealed class CollectionProjector : IDisposable
{
    /// <summary>What an administrator is told when a library scan is required.</summary>
    public const string ScanInstructions =
        "The collection is correct but Jellyfin is not showing it, because its Collections library is not fully set up. "
        + "In the dashboard, open Libraries and run \"Scan All Libraries\". If this remains after the scan, check that the Collections library exists.";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly FranchiseStore _store;
    private readonly ReferenceResolver _resolver;
    private readonly LocationProbe _locations;
    private readonly ICollectionGateway _collections;
    private readonly ProjectionSwitch _switch;
    private readonly ILogger<CollectionProjector> _logger;

    /// <summary>Initializes a new instance of the <see cref="CollectionProjector"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="locations">Bounded storage checks.</param>
    /// <param name="collections">BoxSet operations.</param>
    /// <param name="projectionSwitch">Suspension flag.</param>
    /// <param name="logger">Logger.</param>
    public CollectionProjector(
        FranchiseStore store,
        ReferenceResolver resolver,
        LocationProbe locations,
        ICollectionGateway collections,
        ProjectionSwitch projectionSwitch,
        ILogger<CollectionProjector> logger)
    {
        _store = store;
        _resolver = resolver;
        _locations = locations;
        _collections = collections;
        _switch = projectionSwitch;
        _logger = logger;
    }

    /// <summary>Raised after a projection wrote something or failed, so it can be verified later.</summary>
    public event EventHandler? NeedsVerification;

    /// <summary>Gets a value indicating whether projection is suspended.</summary>
    public bool IsSuspended => _switch.IsSuspended;

    /// <summary>The ownership marker of a franchise.</summary>
    /// <param name="franchiseId">Franchise ID.</param>
    /// <returns>Marker value.</returns>
    public static string MarkerFor(Guid franchiseId) => franchiseId.ToString("N");

    /// <summary>Creates or updates the franchise's BoxSet. Idempotent.</summary>
    /// <param name="franchiseId">Franchise ID.</param>
    /// <returns>Result.</returns>
    public async Task<ProjectionResult> SyncAsync(Guid franchiseId)
    {
        ProjectionResult result;
        var run = new Run();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var stored = await _store.GetAsync(franchiseId).ConfigureAwait(false)
                ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");
            try
            {
                result = await SyncLockedAsync(stored.Document, run).ConfigureAwait(false);

                // Review finding M-3: the document is read before the Jellyfin writes, so an edit saved meanwhile would
                // otherwise show only after the next sync. If anything but this sync's own collection-ID records changed
                // the franchise, project the latest version once more. Bounded to one repeat; the edit's own sync follows.
                var latest = await _store.GetAsync(franchiseId).ConfigureAwait(false);
                if (latest is not null && latest.Document.Revision > stored.Document.Revision + run.Records)
                {
                    run = new Run { Writes = run.Writes };
                    result = await SyncLockedAsync(latest.Document, run).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Projection of franchise {Id} failed", franchiseId);
                result = run.Result(ProjectionStatus.Failed, $"The collection could not be written ({ex.GetType().Name}); see the server log.");
            }
        }
        finally
        {
            _gate.Release();
        }

        if (result.Writes > 0 || result.Status == ProjectionStatus.Failed)
        {
            NeedsVerification?.Invoke(this, EventArgs.Empty);
        }

        // Storage is examined only after the lock is released: a hung mount must not delay other operations.
        return result with { Unresolved = await DiagnoseAsync(run).ConfigureAwait(false) };
    }

    /// <summary>Deletes a franchise and, if requested and owned, its BoxSet.</summary>
    /// <param name="franchiseId">Franchise ID.</param>
    /// <param name="ifMatch">ETag the request is based on.</param>
    /// <param name="deleteCollection">Whether to delete the BoxSet too.</param>
    /// <returns>A task.</returns>
    public async Task DeleteAsync(Guid franchiseId, string? ifMatch, bool deleteCollection)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _store.DeleteAsync(franchiseId, ifMatch, async document =>
            {
                if (!deleteCollection || document.CollectionId is not { } id || _collections.Get(id) is not { } state)
                {
                    return;
                }

                if (!Owns(document, state))
                {
                    throw new FranchiseException(FranchiseError.Conflict, "The collection is not provably owned by this franchise. Nothing was deleted.");
                }

                await _collections.DeleteAsync(id).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Suspends projection and deletes every owned collection. Franchise definitions are kept.</summary>
    /// <returns>One result per franchise. Unreadable franchises are reported as failed.</returns>
    public async Task<IReadOnlyList<CleanupResult>> CleanupAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // Suspend first, so an interrupted cleanup is not undone by the next reconciliation.
            _switch.Suspend();
            var results = new List<CleanupResult>();
            var (franchises, unreadable) = await _store.ScanAsync().ConfigureAwait(false);
            foreach (var franchise in franchises)
            {
                results.Add(new CleanupResult(franchise.Document.Id, await CleanupOneAsync(franchise.Document).ConfigureAwait(false)));
            }

            // Ownership cannot be established without the recorded ID, so nothing is deleted for these.
            results.AddRange(unreadable.Select(id => new CleanupResult(id, CleanupOutcome.Failed)));

            return results;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Allows projection again.</summary>
    /// <returns>A task.</returns>
    public async Task ResumeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _switch.Resume();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private static bool Owns(FranchiseDocument document, CollectionState state)
        => state.IsManaged
            && document.CollectionId == state.Id
            && string.Equals(state.Marker, MarkerFor(document.Id), StringComparison.Ordinal);

    private async Task<CleanupOutcome> CleanupOneAsync(FranchiseDocument document)
    {
        try
        {
            var state = document.CollectionId is { } id ? _collections.Get(id) : null;
            var removed = false;
            if (state is not null && Owns(document, state))
            {
                await _collections.DeleteAsync(state.Id).ConfigureAwait(false);
                removed = true;
                state = null;
            }

            if (state is not null || _collections.FindByMarker(MarkerFor(document.Id)).Any(c => !removed || c.Id != document.CollectionId))
            {
                return CleanupOutcome.NotOwned;
            }

            return removed ? CleanupOutcome.Removed : CleanupOutcome.NothingToRemove;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cleanup of franchise {Id} failed", document.Id);
            return CleanupOutcome.Failed;
        }
    }

    private async Task<ProjectionResult> SyncLockedAsync(FranchiseDocument document, Run run)
    {
        var desired = new List<Guid>();

        // A series that is only the target of an anchor is not part of the franchise: an item sits among its episodes,
        // but the series itself is not a member of the collection (D-034). It is still resolved and reported if missing.
        var listed = document.Views.SelectMany(v => v.All()).Select(ViewNodes.SourceOf).OfType<Guid>().ToHashSet();
        var anchorOnly = document.Views.SelectMany(v => v.All()).Select(ViewNodes.AnchorSourceOf).OfType<Guid>().Where(id => !listed.Contains(id)).ToHashSet();
        var pins = new Dictionary<Guid, MediaRef>();
        foreach (var source in document.Sources)
        {
            var resolution = _resolver.Resolve(source.Ref);
            if (resolution.Item is { } item)
            {
                // A title kept as missing (D-053) is matched by its provider IDs alone. Once it is found it is pinned to that
                // item, like any other title, so a second copy added later does not make it ambiguous.
                if (ReferenceResolver.IsNeverMatched(source.Ref))
                {
                    pins[source.Id] = item.ToRef();
                }

                // Only top-level members: an episode (a special or OVA) is listed by the franchise view, not the collection.
                if (source.Ref.Kind != MediaKind.Episode && !anchorOnly.Contains(source.Id))
                {
                    desired.Add(item.Id);
                }
            }
            else
            {
                run.Unresolved.Add(new UnresolvedSource(source.Id, Reason(resolution.Status)));
                if (resolution.Status == ResolutionStatus.Missing && source.Ref.Path is { } path)
                {
                    run.MissingPaths[source.Id] = path;
                }
            }
        }

        if (pins.Count > 0)
        {
            var pinned = await _store.PinSourcesAsync(document.Id, pins).ConfigureAwait(false);
            if (pinned.Document.Revision != document.Revision)
            {
                run.Records++;
            }

            document = pinned.Document;
        }

        desired = desired.Distinct().ToList();
        var complete = run.Unresolved.Count == 0;

        if (_switch.IsSuspended)
        {
            return run.Result(ProjectionStatus.Suspended, "Projection is suspended.");
        }

        var state = document.CollectionId is { } recorded ? _collections.Get(recorded) : null;
        if (state is not null && !Owns(document, state))
        {
            return run.Result(ProjectionStatus.Conflict, "The recorded collection does not carry this franchise's marker. It was not modified.");
        }

        if (state is null)
        {
            var marker = MarkerFor(document.Id);
            if (_collections.FindByMarker(marker).Count > 0)
            {
                return run.Result(ProjectionStatus.Conflict, "A collection carries this franchise's marker but is not the recorded one. It was not modified; delete it manually, then sync.");
            }

            if (desired.Count == 0)
            {
                return run.Result(ProjectionStatus.Partial, "No source resolves, so no collection was created.");
            }

            // Record the ID before creating, so an interruption cannot leave a collection that is not recorded.
            var planned = _collections.PlannedId(document.Name, marker);
            document = await RecordAsync(document, planned, run).ConfigureAwait(false);
            run.Writes++;
            var created = await _collections.CreateAsync(document.Name, marker).ConfigureAwait(false);
            if (created != planned)
            {
                _logger.LogError(
                    "Franchise {Id}: the collection was created with ID {Created}, not the planned {Planned}. An interruption during creation would need manual repair; please report this",
                    document.Id,
                    created,
                    planned);
            }

            // Only a collection that carries the marker is recorded, so a wrong ID can never confer ownership.
            state = _collections.Get(created);
            if (state is null || !state.IsManaged || !string.Equals(state.Marker, marker, StringComparison.Ordinal))
            {
                return run.Result(ProjectionStatus.Failed, "The new collection could not be verified. Nothing else was modified.");
            }

            document = await RecordAsync(document, created, run).ConfigureAwait(false);
        }

        // A write can silently do nothing (C6), so verify and retry once.
        for (var attempt = 0; ; attempt++)
        {
            var add = desired.Except(state.MemberIds).ToList();

            // While anything is unresolved, remove nothing: absence may be temporary (D-022).
            var remove = complete ? state.MemberIds.Except(desired).ToList() : [];
            var rename = !string.Equals(state.Name, document.Name, StringComparison.Ordinal);
            if (add.Count == 0 && remove.Count == 0 && !rename)
            {
                var unresolved = complete ? null : $"{run.Unresolved.Count} source(s) unresolved.";

                // Reported only; repairing, recreating or scanning is not the plugin's job.
                if (!state.IsInLibrary)
                {
                    return run.Result(ProjectionStatus.LibraryScanRequired, unresolved is null ? ScanInstructions : $"{ScanInstructions} {unresolved}");
                }

                return run.Result(complete ? ProjectionStatus.InSync : ProjectionStatus.Partial, unresolved);
            }

            if (attempt == 2)
            {
                return run.Result(ProjectionStatus.Failed, $"The collection did not reach the expected state ({add.Count} to add, {remove.Count} to remove{(rename ? ", rename" : string.Empty)}).");
            }

            if (add.Count > 0) { run.Writes++; await _collections.AddAsync(state.Id, add).ConfigureAwait(false); }
            if (remove.Count > 0) { run.Writes++; await _collections.RemoveAsync(state.Id, remove).ConfigureAwait(false); }
            if (rename) { run.Writes++; await _collections.RenameAsync(state.Id, document.Name).ConfigureAwait(false); }

            state = _collections.Get(state.Id);
            if (state is null || !Owns(document, state))
            {
                return run.Result(ProjectionStatus.Failed, "The collection disappeared or changed owner during the write.");
            }
        }
    }

    private async Task<FranchiseDocument> RecordAsync(FranchiseDocument document, Guid collectionId, Run run)
    {
        if (document.CollectionId == collectionId)
        {
            return document;
        }

        run.Records++;
        return (await _store.SetCollectionIdAsync(document.Id, collectionId).ConfigureAwait(false)).Document;
    }

    private static UnresolvedReason Reason(ResolutionStatus status) => status switch
    {
        ResolutionStatus.Ambiguous => UnresolvedReason.Ambiguous,
        ResolutionStatus.ReplacementCandidate => UnresolvedReason.ReplacementCandidate,
        _ => UnresolvedReason.Missing
    };

    // Distinguishes removed media from unreadable storage. Checks run together, so the wait is one timeout.
    private async Task<IReadOnlyList<UnresolvedSource>> DiagnoseAsync(Run run)
        => await Task.WhenAll(run.Unresolved.Select(async source =>
            run.MissingPaths.TryGetValue(source.SourceId, out var path)
                && await _locations.CheckAsync(path).ConfigureAwait(false) == LocationState.Unavailable
                    ? source with { Reason = UnresolvedReason.LocationUnavailable }
                    : source)).ConfigureAwait(false);

    private sealed class Run
    {
        public int Writes { get; set; }

        // Collection-ID records this sync wrote to the franchise; each raises its revision by one.
        public int Records { get; set; }

        public List<UnresolvedSource> Unresolved { get; } = [];

        public Dictionary<Guid, string> MissingPaths { get; } = [];

        public ProjectionResult Result(ProjectionStatus status, string? detail) => new(status, detail, Writes, Unresolved);
    }
}
