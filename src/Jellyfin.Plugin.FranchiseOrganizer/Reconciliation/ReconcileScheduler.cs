using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;

/// <summary>
/// Decides when delayed reconciliation runs: after relevant library changes, and to verify collection
/// writes. Verification is limited, so a write that never succeeds cannot loop.
/// </summary>
public sealed class ReconcileScheduler : IDisposable
{
    /// <summary>Most verification runs scheduled without a quiet run in between.</summary>
    public const int MaxVerifications = 3;

    private readonly Reconciler _reconciler;
    private readonly CollectionProjector _projector;
    private readonly Debouncer _debouncer;
    private int _verifications;

    /// <summary>Initializes a new instance of the <see cref="ReconcileScheduler"/> class.</summary>
    /// <param name="reconciler">Reconciler.</param>
    /// <param name="projector">Projector.</param>
    /// <param name="busy">Whether a library scan is running.</param>
    /// <param name="delay">Quiet period.</param>
    /// <param name="logger">Logger.</param>
    public ReconcileScheduler(Reconciler reconciler, CollectionProjector projector, Func<bool> busy, Func<TimeSpan> delay, ILogger<ReconcileScheduler> logger)
    {
        _reconciler = reconciler;
        _projector = projector;
        _debouncer = new Debouncer(() => reconciler.RunAsync(), busy, delay, logger);
        projector.NeedsVerification += OnNeedsVerification;
        reconciler.Completed += OnCompleted;
    }

    /// <summary>Records that series, movies or collections were added or removed.</summary>
    public void LibraryChanged() => _debouncer.Trigger();

    /// <inheritdoc />
    public void Dispose()
    {
        _projector.NeedsVerification -= OnNeedsVerification;
        _reconciler.Completed -= OnCompleted;
        _debouncer.Dispose();
    }

    private void OnNeedsVerification(object? sender, EventArgs e)
    {
        if (Interlocked.Increment(ref _verifications) <= MaxVerifications)
        {
            _debouncer.Trigger();
        }
    }

    private void OnCompleted(object? sender, ReconcileReport report)
    {
        if (report.Quiet)
        {
            Interlocked.Exchange(ref _verifications, 0);
        }
    }
}
