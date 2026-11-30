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

    /// <summary>A write failed or could not be verified. Retry with Sync.</summary>
    Failed
}

/// <summary>Result of a projection.</summary>
/// <param name="Status">Status.</param>
/// <param name="Detail">Explanation for administrators.</param>
public sealed record ProjectionResult(ProjectionStatus Status, string? Detail = null);

/// <summary>Projects each franchise into exactly one BoxSet that it owns (D-002, D-013, D-017).</summary>
public sealed class CollectionProjector : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly FranchiseStore _store;
    private readonly ReferenceResolver _resolver;
    private readonly ICollectionGateway _collections;
    private readonly ILogger<CollectionProjector> _logger;

    /// <summary>Initializes a new instance of the <see cref="CollectionProjector"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="collections">BoxSet operations.</param>
    /// <param name="logger">Logger.</param>
    public CollectionProjector(FranchiseStore store, ReferenceResolver resolver, ICollectionGateway collections, ILogger<CollectionProjector> logger)
    {
        _store = store;
        _resolver = resolver;
        _collections = collections;
        _logger = logger;
    }

    /// <summary>The ownership marker of a franchise.</summary>
    /// <param name="franchiseId">Franchise ID.</param>
    /// <returns>Marker value.</returns>
    public static string MarkerFor(Guid franchiseId) => franchiseId.ToString("N");

    /// <summary>Creates or updates the franchise's BoxSet.</summary>
    /// <param name="franchiseId">Franchise ID.</param>
    /// <returns>Result.</returns>
    public async Task<ProjectionResult> SyncAsync(Guid franchiseId)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var stored = await _store.GetAsync(franchiseId).ConfigureAwait(false)
                ?? throw new FranchiseException(FranchiseError.NotFound, "Franchise not found.");
            try
            {
                return await SyncLockedAsync(stored.Document).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Projection of franchise {Id} failed", franchiseId);
                return new ProjectionResult(ProjectionStatus.Failed, "The collection could not be written; see the server log.");
            }
        }
        finally
        {
            _gate.Release();
        }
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

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private static bool Owns(FranchiseDocument document, CollectionState state)
        => state.IsManaged
            && document.CollectionId == state.Id
            && string.Equals(state.Marker, MarkerFor(document.Id), StringComparison.Ordinal);

    private async Task<ProjectionResult> SyncLockedAsync(FranchiseDocument document)
    {
        var resolutions = document.Sources.Select(s => _resolver.Resolve(s.Ref)).ToList();
        var desired = resolutions.Where(r => r.Item is not null).Select(r => r.Item!.Id).Distinct().ToList();
        var unresolved = resolutions.Count(r => r.Status != ResolutionStatus.Resolved);

        var state = document.CollectionId is { } recorded ? _collections.Get(recorded) : null;
        if (state is not null && !Owns(document, state))
        {
            return new ProjectionResult(ProjectionStatus.Conflict, "The recorded collection does not carry this franchise's marker. It was not modified.");
        }

        if (state is null)
        {
            var marker = MarkerFor(document.Id);
            if (_collections.FindByMarker(marker).Count > 0)
            {
                return new ProjectionResult(ProjectionStatus.Conflict, "A collection carries this franchise's marker but is not the recorded one. It was not modified; delete it manually, then sync.");
            }

            if (desired.Count == 0)
            {
                return new ProjectionResult(ProjectionStatus.Partial, "No source resolves, so no collection was created.");
            }

            var created = await _collections.CreateAsync(document.Name, marker).ConfigureAwait(false);
            document = (await _store.SetCollectionIdAsync(document.Id, created).ConfigureAwait(false)).Document;
            state = _collections.Get(created);
            if (state is null || !Owns(document, state))
            {
                return new ProjectionResult(ProjectionStatus.Failed, "The new collection could not be verified.");
            }
        }

        // A write can silently do nothing (C6), so verify and retry once.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var add = desired.Except(state.MemberIds).ToList();

            // While anything is unresolved, remove nothing: absence may be temporary.
            var remove = unresolved == 0 ? state.MemberIds.Except(desired).ToList() : [];
            var rename = !string.Equals(state.Name, document.Name, StringComparison.Ordinal);
            if (add.Count == 0 && remove.Count == 0 && !rename)
            {
                return unresolved == 0
                    ? new ProjectionResult(ProjectionStatus.InSync)
                    : new ProjectionResult(ProjectionStatus.Partial, $"{unresolved} source(s) unresolved.");
            }

            if (add.Count > 0) { await _collections.AddAsync(state.Id, add).ConfigureAwait(false); }
            if (remove.Count > 0) { await _collections.RemoveAsync(state.Id, remove).ConfigureAwait(false); }
            if (rename) { await _collections.RenameAsync(state.Id, document.Name).ConfigureAwait(false); }

            state = _collections.Get(state.Id);
            if (state is null || !Owns(document, state))
            {
                break;
            }
        }

        var done = state is not null
            && !desired.Except(state.MemberIds).Any()
            && (unresolved > 0 || !state.MemberIds.Except(desired).Any())
            && state.Name == document.Name;
        if (!done)
        {
            return new ProjectionResult(ProjectionStatus.Failed, "The collection did not reach the expected state.");
        }

        return unresolved == 0
            ? new ProjectionResult(ProjectionStatus.InSync)
            : new ProjectionResult(ProjectionStatus.Partial, $"{unresolved} source(s) unresolved.");
    }
}
