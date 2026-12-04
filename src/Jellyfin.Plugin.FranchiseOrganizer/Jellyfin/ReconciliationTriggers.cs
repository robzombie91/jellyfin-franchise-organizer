using Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;

/// <summary>Watches for added or removed series, movies and collections. Episodes need no reconciliation.</summary>
public sealed class LibraryEventListener : IHostedService
{
    private readonly ILibraryManager _libraryManager;
    private readonly ReconcileScheduler _scheduler;

    /// <summary>Initializes a new instance of the <see cref="LibraryEventListener"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="scheduler">Scheduler.</param>
    public LibraryEventListener(ILibraryManager libraryManager, ReconcileScheduler scheduler)
    {
        _libraryManager = libraryManager;
        _scheduler = scheduler;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnChange;
        _libraryManager.ItemRemoved += OnChange;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnChange;
        _libraryManager.ItemRemoved -= OnChange;
        return Task.CompletedTask;
    }

    private void OnChange(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Series or Movie or BoxSet)
        {
            _scheduler.LibraryChanged();
        }
    }
}

/// <summary>Reconciles when a library scan finishes. Discovered by the server through reflection.</summary>
public class ReconcileAfterScan : ILibraryPostScanTask
{
    private readonly Reconciler _reconciler;

    /// <summary>Initializes a new instance of the <see cref="ReconcileAfterScan"/> class.</summary>
    /// <param name="reconciler">Reconciler.</param>
    public ReconcileAfterScan(Reconciler reconciler)
    {
        _reconciler = reconciler;
    }

    /// <inheritdoc />
    public async Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        await _reconciler.RunAsync(cancellationToken).ConfigureAwait(false);
        progress.Report(100);
    }
}

/// <summary>The dashboard task: runs at server start and daily. Discovered by the server through reflection.</summary>
public class ReconcileTask : IScheduledTask
{
    private readonly Reconciler _reconciler;

    /// <summary>Initializes a new instance of the <see cref="ReconcileTask"/> class.</summary>
    /// <param name="reconciler">Reconciler.</param>
    public ReconcileTask(Reconciler reconciler)
    {
        _reconciler = reconciler;
    }

    /// <inheritdoc />
    public string Name => "Reconcile franchises";

    /// <inheritdoc />
    public string Key => "FranchiseOrganizerReconcile";

    /// <inheritdoc />
    public string Description => "Re-resolves franchise references and repairs franchise collections.";

    /// <inheritdoc />
    public string Category => "Franchise Organizer";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        await _reconciler.RunAsync(cancellationToken).ConfigureAwait(false);
        progress.Report(100);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger },
        new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(24).Ticks }
    ];
}
