using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Current reconciliation state.</summary>
/// <param name="Suspended">Whether projection is suspended.</param>
/// <param name="Report">Last run, if any.</param>
/// <param name="BackupProblems">Franchises whose latest backup could not be written.</param>
public record ReconciliationStatus(bool Suspended, ReconcileReport? Report, IReadOnlyList<BackupProblem> BackupProblems);

/// <summary>Cleanup confirmation.</summary>
/// <param name="Confirm">Must be true.</param>
public record CleanupRequest(bool Confirm);

/// <summary>Diagnostics, backup and cleanup. Administrators only.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Admin")]
[Produces("application/json")]
public class MaintenanceController : ControllerBase
{
    private readonly Reconciler _reconciler;
    private readonly CollectionProjector _projector;
    private readonly BackupService _backup;
    private readonly FranchiseStore _store;

    /// <summary>Initializes a new instance of the <see cref="MaintenanceController"/> class.</summary>
    /// <param name="reconciler">Reconciler.</param>
    /// <param name="projector">Projector.</param>
    /// <param name="backup">Backup service.</param>
    /// <param name="store">Franchise store.</param>
    public MaintenanceController(Reconciler reconciler, CollectionProjector projector, BackupService backup, FranchiseStore store)
    {
        _store = store;
        _reconciler = reconciler;
        _projector = projector;
        _backup = backup;
    }

    /// <summary>Gets the last reconciliation report.</summary>
    /// <returns>Status.</returns>
    [HttpGet("Reconciliation")]
    public ActionResult<ReconciliationStatus> Status() => new ReconciliationStatus(_projector.IsSuspended, _reconciler.LastReport, _store.BackupProblems);

    /// <summary>Reconciles now.</summary>
    /// <returns>Status.</returns>
    [HttpPost("Reconciliation")]
    public async Task<ActionResult<ReconciliationStatus>> Run()
    {
        // Not tied to the request: a disconnecting client must not cut a run short.
        var report = await _reconciler.RunAsync(CancellationToken.None).ConfigureAwait(false);
        return new ReconciliationStatus(_projector.IsSuspended, report, _store.BackupProblems);
    }

    /// <summary>Downloads all franchise definitions. Contains the stored titles and paths of referenced media.</summary>
    /// <returns>Export file.</returns>
    [HttpGet("Export")]
    public async Task<ContentResult> Export() => Content(await _backup.ExportAsync().ConfigureAwait(false), "application/json");

    /// <summary>Restores franchises missing from this server, then reconciles.</summary>
    /// <param name="file">Export file.</param>
    /// <returns>Result.</returns>
    [HttpPost("Import")]
    [RequestSizeLimit(256L * 1024 * 1024)] // an export can carry uploaded artwork (base64)
    public async Task<ActionResult<ImportResult>> Import([FromBody] JsonElement file)
    {
        var result = await _backup.ImportAsync(file.GetRawText()).ConfigureAwait(false);
        await _reconciler.RunAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Before uninstalling: deletes the collections the plugin owns and suspends projection. Franchise
    /// definitions are kept.
    /// </summary>
    /// <param name="request">Confirmation.</param>
    /// <returns>One result per franchise.</returns>
    [HttpPost("Cleanup")]
    public async Task<ActionResult<IReadOnlyList<CleanupResult>>> Cleanup([FromBody] CleanupRequest request)
    {
        if (!request.Confirm)
        {
            throw new FranchiseException(FranchiseError.Invalid, "Cleanup requires \"confirm\": true.");
        }

        var results = await _projector.CleanupAsync().ConfigureAwait(false);
        await _reconciler.RunAsync(CancellationToken.None).ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>Resumes projection after a cleanup and recreates collections.</summary>
    /// <returns>Status.</returns>
    [HttpPost("Resume")]
    public async Task<ActionResult<ReconciliationStatus>> Resume()
    {
        await _projector.ResumeAsync().ConfigureAwait(false);
        return await Run().ConfigureAwait(false);
    }
}
