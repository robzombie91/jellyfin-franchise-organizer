using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>A document together with the ETag of its stored bytes.</summary>
/// <param name="Document">Document.</param>
/// <param name="ETag">Quoted entity tag.</param>
public sealed record StoredFranchise(FranchiseDocument Document, string ETag);

/// <summary>
/// One JSON file per franchise (D-008): atomic replacement, rolling backups, quarantine of corrupt files,
/// and rejection of stale edits (D-014). All access to a franchise is serialised by a per-franchise lock.
/// </summary>
public sealed class FranchiseStore
{
    /// <summary>Number of backups kept per franchise.</summary>
    public const int BackupsKept = 10;

    /// <summary>Serialization used for stored and exported documents.</summary>
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<Guid, BackupProblem> _backupProblems = new();
    private long _generation;

    /// <summary>Gets a counter that changes whenever any franchise is written, restored or deleted. Caches key on it.</summary>
    public long Generation => Interlocked.Read(ref _generation);
    private readonly string _root;
    private readonly ILogger<FranchiseStore> _logger;

    /// <summary>
    /// Gets the franchises whose last backup could not be written (review finding L-4). The edit itself was saved;
    /// an entry clears when a later backup of that franchise succeeds or the franchise is deleted.
    /// </summary>
    public IReadOnlyList<BackupProblem> BackupProblems => [.. _backupProblems.Values.OrderBy(p => p.Since)];

    /// <summary>Initializes a new instance of the <see cref="FranchiseStore"/> class.</summary>
    /// <param name="root">Plugin data directory.</param>
    /// <param name="logger">Logger.</param>
    public FranchiseStore(string root, ILogger<FranchiseStore> logger)
    {
        _root = root;
        _logger = logger;
        RemoveInterruptedWrites();
    }

    private string MainDir => Path.Combine(_root, "franchises");

    /// <summary>The IDs of all franchises, including any whose main file was lost but has backups.</summary>
    /// <returns>IDs.</returns>
    public IReadOnlyList<Guid> ListIds()
    {
        var files = Directory.Exists(MainDir) ? Directory.EnumerateFiles(MainDir, "*.json").Select(Path.GetFileNameWithoutExtension) : [];
        var backupRoot = Path.Combine(_root, "backups");
        var backups = Directory.Exists(backupRoot) ? Directory.EnumerateDirectories(backupRoot).Select(Path.GetFileName) : [];
        return files.Concat(backups)
            .Select(n => Guid.TryParseExact(n, "N", out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Order()
            .ToList();
    }

    /// <summary>Loads every readable franchise. Unreadable ones are logged and skipped.</summary>
    /// <returns>Franchises ordered by name.</returns>
    public async Task<IReadOnlyList<StoredFranchise>> ListAsync() => (await ScanAsync().ConfigureAwait(false)).Franchises;

    /// <summary>Loads every franchise and reports those that cannot be read.</summary>
    /// <returns>Readable franchises ordered by name, and the IDs of unreadable ones.</returns>
    public async Task<(IReadOnlyList<StoredFranchise> Franchises, IReadOnlyList<Guid> Unreadable)> ScanAsync()
    {
        var result = new List<StoredFranchise>();
        var unreadable = new List<Guid>();
        foreach (var id in ListIds())
        {
            try
            {
                // Checked under the lock, so a deletion since the listing is not mistaken for damage.
                var (existed, stored) = await LockedAsync(id, () => Task.FromResult((Exists(id), Load(id)))).ConfigureAwait(false);
                if (stored is not null)
                {
                    result.Add(stored);
                }
                else if (existed)
                {
                    unreadable.Add(id);
                }
            }
            catch (Exception ex) when (ex is FranchiseException or IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Franchise {Id} could not be loaded", id);
                unreadable.Add(id);
            }
        }

        return (result.OrderBy(s => s.Document.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Document.Id).ToList(), unreadable);
    }

    /// <summary>
    /// Writes an imported franchise, keeping its revision. Never replaces a readable one, or one with a newer
    /// schema. Unusable remains of a damaged franchise are moved to quarantine.
    /// </summary>
    /// <param name="document">Document.</param>
    /// <returns>False if the franchise already exists.</returns>
    public Task<bool> RestoreAsync(FranchiseDocument document) => LockedAsync(document.Id, () =>
    {
        try
        {
            if (Load(document.Id) is not null)
            {
                return Task.FromResult(false);
            }
        }
        catch (FranchiseException)
        {
            return Task.FromResult(false);
        }

        // Left in place, unusable backups with higher revisions would push the new one out of retention.
        var backups = BackupDir(document.Id);
        if (Directory.Exists(backups))
        {
            foreach (var unusable in Directory.GetFiles(backups))
            {
                MoveAside(unusable, "quarantine", document.Id);
            }
        }

        Write(document);
        return Task.FromResult(true);
    });

    /// <summary>Loads one franchise.</summary>
    /// <param name="id">Franchise ID.</param>
    /// <returns>The franchise, or null if it does not exist or was unrecoverably corrupt.</returns>
    public Task<StoredFranchise?> GetAsync(Guid id) => LockedAsync(id, () => Task.FromResult(Load(id)));

    /// <summary>Writes a new franchise.</summary>
    /// <param name="document">Document. Its revision is set to 1.</param>
    /// <returns>The stored franchise.</returns>
    public Task<StoredFranchise> CreateAsync(FranchiseDocument document) => LockedAsync(document.Id, () =>
    {
        if (Exists(document.Id))
        {
            throw new FranchiseException(FranchiseError.Conflict, "Franchise already exists.");
        }

        return Task.FromResult(Write(document with { Revision = 1 }));
    });

    /// <summary>Applies a user edit if the caller's version is current.</summary>
    /// <param name="id">Franchise ID.</param>
    /// <param name="ifMatch">ETag the edit is based on.</param>
    /// <param name="change">Edit.</param>
    /// <returns>The stored franchise.</returns>
    public Task<StoredFranchise> UpdateAsync(Guid id, string? ifMatch, Func<FranchiseDocument, FranchiseDocument> change)
        => LockedAsync(id, () =>
        {
            var current = RequireCurrent(id, ifMatch);
            var next = change(current.Document) with { Id = id, Revision = current.Document.Revision + 1 };
            return Task.FromResult(Write(next));
        });

    /// <summary>
    /// Undoes a change (D-053 Undo): puts back the name, sources and orders of revision <paramref name="before"/>, as a new revision,
    /// but only while the franchise still holds what revision <paramref name="applied"/> wrote. Writes that change no user-editable
    /// data (the recorded collection) do not count as changes.
    /// </summary>
    /// <param name="id">Franchise ID.</param>
    /// <param name="before">The revision to go back to.</param>
    /// <param name="applied">The revision the change wrote.</param>
    /// <returns>The stored franchise.</returns>
    public Task<StoredFranchise> RevertAsync(Guid id, long before, long applied) => LockedAsync(id, () =>
    {
        var current = Load(id) ?? throw NotFound();
        var gone = new FranchiseException(FranchiseError.Conflict, "That version is no longer among the franchise's backups, so it cannot be undone here.");
        var written = Backup(id, applied) ?? throw gone;
        var previous = Backup(id, before) ?? throw gone;
        if (!SameContent(current.Document, written))
        {
            throw new FranchiseException(FranchiseError.PreconditionFailed, "The franchise was changed after the template was applied, so Undo is no longer available.");
        }

        return Task.FromResult(Write(current.Document with { Name = previous.Name, Sources = previous.Sources, Views = previous.Views, Revision = current.Document.Revision + 1 }));
    });

    private FranchiseDocument? Backup(Guid id, long revision)
    {
        var path = Path.Combine(BackupDir(id), string.Create(CultureInfo.InvariantCulture, $"{revision:D12}.json"));
        return File.Exists(path) && TryParse(id, File.ReadAllBytes(path), out var document, out _) ? document : null;
    }

    private static bool SameContent(FranchiseDocument a, FranchiseDocument b)
        => JsonSerializer.Serialize(new { a.Name, a.Sources, a.Views }, Json) == JsonSerializer.Serialize(new { b.Name, b.Sources, b.Views }, Json);

    /// <summary>Records the projected BoxSet on the latest document. Changes no user-editable data.</summary>
    /// <param name="id">Franchise ID.</param>
    /// <param name="collectionId">BoxSet ID.</param>
    /// <returns>The stored franchise.</returns>
    public Task<StoredFranchise> SetCollectionIdAsync(Guid id, Guid collectionId) => LockedAsync(id, () =>
    {
        var current = Load(id) ?? throw NotFound();
        return Task.FromResult(Write(current.Document with { CollectionId = collectionId, Revision = current.Document.Revision + 1 }));
    });

    /// <summary>
    /// Pins sources that were never matched (a template title kept as missing, D-053) to the item they now resolve to.
    /// A source that was matched or edited meanwhile is left as it is.
    /// </summary>
    /// <param name="id">Franchise ID.</param>
    /// <param name="pins">The reference to store, by source ID.</param>
    /// <returns>The franchise after the change, or unchanged if nothing was pinned.</returns>
    public Task<StoredFranchise> PinSourcesAsync(Guid id, IReadOnlyDictionary<Guid, MediaRef> pins) => LockedAsync(id, () =>
    {
        var current = Load(id) ?? throw NotFound();
        var changed = false;
        var sources = current.Document.Sources.Select(s =>
        {
            if (!pins.TryGetValue(s.Id, out var pin) || s.Ref.LastItemId != Guid.Empty || !string.IsNullOrEmpty(s.Ref.Path) || pin.Kind != s.Ref.Kind)
            {
                return s;
            }

            changed = true;
            return s with { Ref = pin };
        }).ToList();
        return Task.FromResult(changed ? Write(current.Document with { Sources = sources, Revision = current.Document.Revision + 1 }) : current);
    });

    /// <summary>Deletes a franchise if the caller's version is current. A copy is kept under <c>deleted/</c>.</summary>
    /// <param name="id">Franchise ID.</param>
    /// <param name="ifMatch">ETag the request is based on.</param>
    /// <param name="beforeDelete">Runs after the version check; throwing keeps the franchise.</param>
    /// <returns>A task.</returns>
    public Task DeleteAsync(Guid id, string? ifMatch, Func<FranchiseDocument, Task>? beforeDelete = null)
        => LockedAsync(id, async () =>
        {
            var current = RequireCurrent(id, ifMatch);
            if (beforeDelete is not null)
            {
                await beforeDelete(current.Document).ConfigureAwait(false);
            }

            // Backups go first: a main file without backups is intact, whereas backups without a main
            // file would be treated as a lost file and restored.
            var backups = BackupDir(id);
            if (Directory.Exists(backups))
            {
                Directory.Delete(backups, true);
            }

            MoveAside(MainPath(id), "deleted", id);
            _backupProblems.TryRemove(id, out _);
            Interlocked.Increment(ref _generation);

            return true;
        });

    private static FranchiseException NotFound() => new(FranchiseError.NotFound, "Franchise not found.");

    private static string ETagOf(long revision, byte[] bytes)
        => string.Create(CultureInfo.InvariantCulture, $"\"r{revision}-{Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 8))}\"");

    /// <summary>Replaces a file so that readers see either the old or the new content.</summary>
    /// <param name="path">Target.</param>
    /// <param name="bytes">Content.</param>
    internal static void WriteAtomic(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }

            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp); // No-op after a successful move.
        }
    }

    private bool Exists(Guid id) => File.Exists(MainPath(id)) || Directory.Exists(BackupDir(id));

    // A crash during a write leaves only a temporary file; the target still holds the previous version.
    private void RemoveInterruptedWrites()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        foreach (var temp in Directory.EnumerateFiles(_root, ".*.tmp", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            _logger.LogWarning("Removing the remains of an interrupted write: {Path}", temp);
            File.Delete(temp);
        }
    }

    private string MainPath(Guid id) => Path.Combine(MainDir, $"{id:N}.json");

    private string BackupDir(Guid id) => Path.Combine(_root, "backups", $"{id:N}");

    private StoredFranchise RequireCurrent(Guid id, string? ifMatch)
    {
        var current = Load(id) ?? throw NotFound();
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            throw new FranchiseException(FranchiseError.PreconditionRequired, "An If-Match header is required.");
        }

        return string.Equals(ifMatch.Trim(), current.ETag, StringComparison.Ordinal)
            ? current
            : throw new FranchiseException(FranchiseError.PreconditionFailed, "The franchise changed since it was read.");
    }

    private StoredFranchise Write(FranchiseDocument document)
    {
        // The lowest schema the content needs (D-034): reconciliation and restoration never migrate a file, so an older
        // build can still read what it could read before. Only an edit that uses a newer feature raises the version.
        document = document with { SchemaVersion = FranchiseDocument.RequiredSchema(document) };
        if (DocumentValidator.Validate(document, document.Id) is { } problem)
        {
            throw new FranchiseException(FranchiseError.Invalid, problem);
        }

        var bytes = Serialize(document);
        WriteAtomic(MainPath(document.Id), bytes);
        Interlocked.Increment(ref _generation);
        try
        {
            var backups = BackupDir(document.Id);
            WriteAtomic(Path.Combine(backups, string.Create(CultureInfo.InvariantCulture, $"{document.Revision:D12}.json")), bytes);
            foreach (var old in Directory.GetFiles(backups, "*.json").OrderDescending(StringComparer.Ordinal).Skip(BackupsKept))
            {
                File.Delete(old);
            }

            _backupProblems.TryRemove(document.Id, out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The edit is already committed; failing the request now would misreport it. It is reported in the
            // reconciliation status instead, so it is not only in the log.
            _logger.LogError(ex, "Backup of franchise {Id} failed", document.Id);
            _backupProblems.AddOrUpdate(
                document.Id,
                _ => new BackupProblem(document.Id, document.Name, DateTimeOffset.UtcNow, ex.Message),
                (_, old) => old with { Name = document.Name, Reason = ex.Message });
        }

        return new StoredFranchise(document, ETagOf(document.Revision, bytes));
    }

    // Builds that predate schema 3 reject unknown members, so a file below 3 must not carry its newer (default) members.
    private static byte[] Serialize(FranchiseDocument document)
    {
        if (document.SchemaVersion >= 3)
        {
            return JsonSerializer.SerializeToUtf8Bytes(document, Json);
        }

        var root = JsonSerializer.SerializeToNode(document, Json)!.AsObject();
        foreach (var view in root["views"]!.AsArray())
        {
            view!.AsObject().Remove("ordering");
            view.AsObject().Remove("entryOverrides");
        }

        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(Json));
    }

    private StoredFranchise? Load(Guid id)
    {
        var path = MainPath(id);
        if (File.Exists(path))
        {
            var bytes = File.ReadAllBytes(path);
            if (TryParse(id, bytes, out var document, out var problem))
            {
                return new StoredFranchise(document!, ETagOf(document!.Revision, bytes));
            }

            var quarantined = MoveAside(path, "quarantine", id);
            _logger.LogError("Franchise {Id} is corrupt ({Problem}); moved to {Path}", id, problem, quarantined);
        }
        else if (!Directory.Exists(BackupDir(id)))
        {
            return null;
        }

        var backups = BackupDir(id);
        foreach (var backup in Directory.Exists(backups) ? Directory.GetFiles(backups, "*.json").OrderDescending(StringComparer.Ordinal).ToArray() : [])
        {
            var copy = File.ReadAllBytes(backup);
            if (TryParse(id, copy, out var restored, out _))
            {
                WriteAtomic(path, copy);
                _logger.LogWarning("Franchise {Id} restored from backup revision {Revision}", id, restored!.Revision);
                return new StoredFranchise(restored, ETagOf(restored.Revision, copy));
            }
        }

        // The empty folder keeps the franchise listed as unreadable until it is restored by an import.
        Directory.CreateDirectory(BackupDir(id));
        _logger.LogError("Franchise {Id} has no usable backup", id);
        return null;
    }

    // Returns false for corrupt content. Throws for a newer schema, which must be left untouched.
    private static bool TryParse(Guid id, byte[] bytes, out FranchiseDocument? document, out string? problem)
    {
        document = null;
        try
        {
            using (var raw = JsonDocument.Parse(bytes))
            {
                if (raw.RootElement.ValueKind == JsonValueKind.Object
                    && raw.RootElement.TryGetProperty("schemaVersion", out var version)
                    && version.TryGetInt32(out var number)
                    && number > FranchiseDocument.CurrentSchemaVersion)
                {
                    throw new FranchiseException(FranchiseError.Conflict, $"Franchise uses newer schema version {number}.");
                }
            }

            document = JsonSerializer.Deserialize<FranchiseDocument>(bytes, Json);
            problem = document is null ? "empty document" : DocumentValidator.Validate(document, id);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            problem = ex.Message;
        }

        return problem is null;
    }

    private string MoveAside(string path, string folder, Guid id)
    {
        var directory = Path.Combine(_root, folder);
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{id:N}.{DateTime.UtcNow:yyyyMMddHHmmssfff}.{Guid.NewGuid():N}.json"));
        File.Move(path, target);
        return target;
    }

    private async Task<T> LockedAsync<T>(Guid id, Func<Task<T>> action)
    {
        var gate = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }
}

/// <summary>A franchise whose latest backup could not be written.</summary>
/// <param name="Id">Franchise ID.</param>
/// <param name="Name">Franchise name when the backup failed.</param>
/// <param name="Since">When backups first started failing.</param>
/// <param name="Reason">The latest error.</param>
public record BackupProblem(Guid Id, string Name, DateTimeOffset Since, string Reason);
