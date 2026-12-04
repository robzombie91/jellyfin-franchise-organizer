using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;

namespace Jellyfin.Plugin.FranchiseOrganizer.Services;

/// <summary>An exported configuration.</summary>
public sealed record ExportFile
{
    /// <summary>Gets the export format version.</summary>
    public required int ExportVersion { get; init; }

    /// <summary>Gets the export time.</summary>
    public DateTimeOffset ExportedAt { get; init; }

    /// <summary>Gets the franchises.</summary>
    public required IReadOnlyList<FranchiseDocument> Franchises { get; init; }

    /// <summary>Gets franchises that could not be read and are therefore not in the export.</summary>
    public IReadOnlyList<Guid> Unreadable { get; init; } = [];
}

/// <summary>Result of an import.</summary>
/// <param name="Restored">Franchises written.</param>
/// <param name="Skipped">Franchises that already exist and were left unchanged.</param>
public sealed record ImportResult(IReadOnlyList<Guid> Restored, IReadOnlyList<Guid> Skipped);

/// <summary>Exports and restores franchise definitions.</summary>
public sealed class BackupService
{
    /// <summary>Format version.</summary>
    public const int CurrentExportVersion = 1;

    /// <summary>Most franchises accepted in one import.</summary>
    public const int MaxFranchises = 500;

    private readonly FranchiseStore _store;

    /// <summary>Initializes a new instance of the <see cref="BackupService"/> class.</summary>
    /// <param name="store">Store.</param>
    public BackupService(FranchiseStore store)
    {
        _store = store;
    }

    /// <summary>Exports every readable franchise.</summary>
    /// <returns>JSON.</returns>
    public async Task<string> ExportAsync()
    {
        var (franchises, unreadable) = await _store.ScanAsync().ConfigureAwait(false);
        var file = new ExportFile
        {
            ExportVersion = CurrentExportVersion,
            ExportedAt = DateTimeOffset.UtcNow,
            Franchises = franchises.Select(f => f.Document).ToList(),
            Unreadable = unreadable
        };
        return JsonSerializer.Serialize(file, FranchiseStore.Json);
    }

    /// <summary>
    /// Restores franchises that do not exist. The whole file is validated before anything is written,
    /// and existing franchises are never overwritten.
    /// </summary>
    /// <param name="json">Export file content.</param>
    /// <returns>Result.</returns>
    public async Task<ImportResult> ImportAsync(string json)
    {
        ExportFile? file;
        try
        {
            file = JsonSerializer.Deserialize<ExportFile>(json, FranchiseStore.Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw Invalid("The file is not a valid export.");
        }

        if (file?.Franchises is null || file.ExportVersion != CurrentExportVersion)
        {
            throw Invalid("The file is not a supported export.");
        }

        if (file.Franchises.Count > MaxFranchises)
        {
            throw Invalid($"At most {MaxFranchises} franchises can be imported.");
        }

        foreach (var document in file.Franchises)
        {
            if ((document is null ? "empty entry" : DocumentValidator.Validate(document, document.Id)) is { } problem)
            {
                throw Invalid($"Nothing was imported: {problem}.");
            }
        }

        if (file.Franchises.Select(f => f.Id).Distinct().Count() != file.Franchises.Count)
        {
            throw Invalid("Nothing was imported: duplicate franchise ID.");
        }

        var restored = new List<Guid>();
        var skipped = new List<Guid>();
        foreach (var document in file.Franchises)
        {
            (await _store.RestoreAsync(document).ConfigureAwait(false) ? restored : skipped).Add(document.Id);
        }

        return new ImportResult(restored, skipped);
    }

    private static FranchiseException Invalid(string message) => new(FranchiseError.Invalid, message);
}
