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

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();
    private readonly string _root;
    private readonly ILogger<FranchiseStore> _logger;

    /// <summary>Initializes a new instance of the <see cref="FranchiseStore"/> class.</summary>
    /// <param name="root">Plugin data directory.</param>
    /// <param name="logger">Logger.</param>
    public FranchiseStore(string root, ILogger<FranchiseStore> logger)
    {
        _root = root;
        _logger = logger;
    }

    private string MainDir => Path.Combine(_root, "franchises");

    /// <summary>Loads every readable franchise. Unreadable ones are logged and skipped.</summary>
    /// <returns>Franchises ordered by name.</returns>
    public async Task<IReadOnlyList<StoredFranchise>> ListAsync()
    {
        var result = new List<StoredFranchise>();
        if (!Directory.Exists(MainDir))
        {
            return result;
        }

        foreach (var file in Directory.EnumerateFiles(MainDir, "*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id))
            {
                continue;
            }

            try
            {
                if (await GetAsync(id).ConfigureAwait(false) is { } stored)
                {
                    result.Add(stored);
                }
            }
            catch (Exception ex) when (ex is FranchiseException or IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Franchise {Id} could not be loaded", id);
            }
        }

        return result.OrderBy(s => s.Document.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Document.Id).ToList();
    }

    /// <summary>Loads one franchise.</summary>
    /// <param name="id">Franchise ID.</param>
    /// <returns>The franchise, or null if it does not exist or was unrecoverably corrupt.</returns>
    public Task<StoredFranchise?> GetAsync(Guid id) => LockedAsync(id, () => Task.FromResult(Load(id)));

    /// <summary>Writes a new franchise.</summary>
    /// <param name="document">Document. Its revision is set to 1.</param>
    /// <returns>The stored franchise.</returns>
    public Task<StoredFranchise> CreateAsync(FranchiseDocument document) => LockedAsync(document.Id, () =>
    {
        if (File.Exists(MainPath(document.Id)))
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

    /// <summary>Records the projected BoxSet on the latest document. Changes no user-editable data.</summary>
    /// <param name="id">Franchise ID.</param>
    /// <param name="collectionId">BoxSet ID.</param>
    /// <returns>The stored franchise.</returns>
    public Task<StoredFranchise> SetCollectionIdAsync(Guid id, Guid collectionId) => LockedAsync(id, () =>
    {
        var current = Load(id) ?? throw NotFound();
        return Task.FromResult(Write(current.Document with { CollectionId = collectionId, Revision = current.Document.Revision + 1 }));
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

            MoveAside(MainPath(id), "deleted", id);
            var backups = BackupDir(id);
            if (Directory.Exists(backups))
            {
                Directory.Delete(backups, true);
            }

            return true;
        });

    private static FranchiseException NotFound() => new(FranchiseError.NotFound, "Franchise not found.");

    private static string ETagOf(long revision, byte[] bytes)
        => string.Create(CultureInfo.InvariantCulture, $"\"r{revision}-{Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 8))}\"");

    private static void WriteAtomic(string path, byte[] bytes)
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
        if (DocumentValidator.Validate(document, document.Id) is { } problem)
        {
            throw new FranchiseException(FranchiseError.Invalid, problem);
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, Json);
        WriteAtomic(MainPath(document.Id), bytes);
        try
        {
            var backups = BackupDir(document.Id);
            WriteAtomic(Path.Combine(backups, string.Create(CultureInfo.InvariantCulture, $"{document.Revision:D12}.json")), bytes);
            foreach (var old in Directory.GetFiles(backups, "*.json").OrderDescending(StringComparer.Ordinal).Skip(BackupsKept))
            {
                File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The edit is already committed; failing the request now would misreport it.
            _logger.LogError(ex, "Backup of franchise {Id} failed", document.Id);
        }

        return new StoredFranchise(document, ETagOf(document.Revision, bytes));
    }

    private StoredFranchise? Load(Guid id)
    {
        var path = MainPath(id);
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(path);
        if (TryParse(id, bytes, out var document, out var problem))
        {
            return new StoredFranchise(document!, ETagOf(document!.Revision, bytes));
        }

        var quarantined = MoveAside(path, "quarantine", id);
        _logger.LogError("Franchise {Id} is corrupt ({Problem}); moved to {Path}", id, problem, quarantined);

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
