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

    /// <summary>Gets the uploaded artwork of the exported franchises (images only; descriptions, sort names and other presentation settings are not part of the export).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExportedArtwork>? CustomArtwork { get; init; }
}

/// <summary>One uploaded image in an export.</summary>
/// <param name="FranchiseId">Franchise.</param>
/// <param name="Slot">poster or backdrop.</param>
/// <param name="ContentType">image/jpeg, image/png or image/webp (informational; the content is inspected again on import).</param>
/// <param name="Data">The file, base64.</param>
public sealed record ExportedArtwork(Guid FranchiseId, string Slot, string ContentType, string Data);

/// <summary>Result of an import.</summary>
/// <param name="Restored">Franchises written.</param>
/// <param name="Skipped">Franchises that already exist and were left unchanged.</param>
/// <param name="ArtworkRestored">Uploaded images restored (only for franchises that were restored).</param>
/// <param name="ArtworkSkipped">Uploaded images not restored (their franchise already existed, or the settings file is unreadable).</param>
public sealed record ImportResult(IReadOnlyList<Guid> Restored, IReadOnlyList<Guid> Skipped, int ArtworkRestored = 0, int ArtworkSkipped = 0);

/// <summary>Exports and restores franchise definitions.</summary>
public sealed class BackupService
{
    /// <summary>Format version.</summary>
    public const int CurrentExportVersion = 1;

    /// <summary>Most franchises accepted in one import.</summary>
    public const int MaxFranchises = 500;

    private readonly FranchiseStore _store;
    private readonly FranchiseSettings? _settings;

    /// <summary>Initializes a new instance of the <see cref="BackupService"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="settings">Presentation settings and uploaded artwork (without it, artwork is neither exported nor imported).</param>
    public BackupService(FranchiseStore store, FranchiseSettings? settings = null)
    {
        _store = store;
        _settings = settings;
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
            Unreadable = unreadable,
            CustomArtwork = ArtworkOf(franchises.Select(f => f.Document.Id).ToList())
        };
        return JsonSerializer.Serialize(file, FranchiseStore.Json);
    }

    private List<ExportedArtwork>? ArtworkOf(List<Guid> ids)
    {
        if (_settings is null || _settings.Problem is not null) { return null; }
        var found = new List<ExportedArtwork>();
        foreach (var id in ids)
        {
            var art = _settings.ArtworkOf(id);
            foreach (var (slot, image) in new[] { ("poster", art.PosterCustom), ("backdrop", art.BackdropCustom) })
            {
                if (image is not null && _settings.Images.ReadVerified(id, image) is { } bytes) { found.Add(new ExportedArtwork(id, slot, image.ContentType, Convert.ToBase64String(bytes))); }
            }
        }

        return found.Count == 0 ? null : found;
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

        // Uploaded images are validated like any upload (real content, size, dimensions) before anything is written.
        var images = new List<(Guid Id, ArtworkSlot Slot, byte[] Data)>();
        foreach (var entry in file.CustomArtwork ?? [])
        {
            if (entry is null || !Enum.TryParse<ArtworkSlot>(entry.Slot, true, out var slot) || !Enum.IsDefined(slot)) { throw Invalid("Nothing was imported: an artwork entry has an unknown slot."); }
            if (file.Franchises.All(f => f.Id != entry.FranchiseId)) { throw Invalid("Nothing was imported: an artwork entry belongs to no franchise in the file."); }
            byte[] data;
            try { data = Convert.FromBase64String(entry.Data ?? string.Empty); }
            catch (FormatException) { throw Invalid("Nothing was imported: an artwork entry is not valid base64."); }
            try { ImageInspector.Inspect(data); }
            catch (FranchiseException ex) { throw Invalid($"Nothing was imported: the {entry.Slot} of franchise {entry.FranchiseId:N} is not an acceptable image. {ex.Message}"); }
            if (images.Any(i => i.Id == entry.FranchiseId && i.Slot == slot)) { throw Invalid("Nothing was imported: duplicate artwork entry."); }
            images.Add((entry.FranchiseId, slot, data));
        }

        var restored = new List<Guid>();
        var skipped = new List<Guid>();
        foreach (var document in file.Franchises)
        {
            (await _store.RestoreAsync(document).ConfigureAwait(false) ? restored : skipped).Add(document.Id);
        }

        // A restored franchise is new on this server: it starts with this server's new-franchise defaults (an export carries no presentation settings).
        foreach (var id in restored) { _settings?.ApplyNewFranchiseDefaults(id); }

        var artworkRestored = 0;
        var artworkSkipped = 0;
        if (_settings is not null && images.Count > 0)
        {
            await _settings.Images.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (var group in images.GroupBy(i => i.Id))
                {
                    if (!restored.Contains(group.Key)) { artworkSkipped += group.Count(); continue; }
                    try
                    {
                        var poster = (CustomImage?)null;
                        var backdrop = (CustomImage?)null;
                        foreach (var (id, slot, data) in group)
                        {
                            var (token, _) = _settings.Images.Stage(data);
                            var image = _settings.Images.Commit(id, slot, token);
                            _settings.Images.Release(token);
                            if (slot == ArtworkSlot.Poster) { poster = image; } else { backdrop = image; }
                        }

                        _settings.Apply(group.Key, new PresentationChange(Artwork: new FranchiseArtwork(null, null, poster, backdrop)), null);
                        artworkRestored += group.Count();
                    }
                    catch (FranchiseException)
                    {
                        artworkSkipped += group.Count(); // an unreadable settings file refuses the write; the franchise itself is restored
                    }
                    finally
                    {
                        if (_settings.Problem is null) { _settings.Images.Prune(group.Key, _settings.ReferencedArtworkFiles(group.Key)); }
                    }
                }
            }
            finally
            {
                _settings.Images.Gate.Release();
            }
        }

        return new ImportResult(restored, skipped, artworkRestored, artworkSkipped);
    }

    private static FranchiseException Invalid(string message) => new(FranchiseError.Invalid, message);
}
