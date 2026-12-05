using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>Which artwork slot.</summary>
public enum ArtworkSlot
{
    /// <summary>The poster (2:3 recommended).</summary>
    Poster,

    /// <summary>The backdrop (16:9 recommended).</summary>
    Backdrop,
}

/// <summary>
/// An uploaded image that has been accepted for a franchise slot. The file name is generated from the content (never from the client's name), so a replaced
/// image is a different file and an unsaved or failed upload can never change what is displayed.
/// </summary>
/// <param name="File">Generated file name, e.g. <c>poster-0123456789ab.png</c>, inside the franchise's artwork folder.</param>
/// <param name="Sha256">SHA-256 of the content (hex).</param>
/// <param name="Bytes">Size.</param>
/// <param name="Width">Pixels.</param>
/// <param name="Height">Pixels.</param>
/// <param name="ContentType">image/jpeg, image/png or image/webp.</param>
public sealed record CustomImage(string File, string Sha256, long Bytes, int Width, int Height, string ContentType)
{
    /// <summary>Gets a short token that changes when the content does (used to bust caches in image URLs).</summary>
    public string Version => Sha256.Length >= 12 ? Sha256[..12] : Sha256;
}

/// <summary>
/// Plugin-managed storage for uploaded franchise artwork: <c>artwork/&lt;franchise id&gt;/&lt;slot&gt;-&lt;hash&gt;.&lt;ext&gt;</c> beside the franchise documents, plus a short-lived
/// <c>artwork/_staging</c> area. An upload is first STAGED (validated, held under a random token, referenced by nothing); only a saved presentation change commits it,
/// so cancelling a draft changes nothing. Nothing here touches media, NFOs or the artwork of any library item.
/// </summary>
public sealed partial class CustomArtworkStore
{
    private static readonly TimeSpan StagingLifetime = TimeSpan.FromHours(1);
    private const int MaxStaged = 24;

    private readonly string _root;
    private readonly string _deleted;
    private readonly ILogger? _logger;

    /// <summary>Initializes a new instance of the <see cref="CustomArtworkStore"/> class.</summary>
    /// <param name="root">Plugin data folder.</param>
    /// <param name="logger">Logger.</param>
    public CustomArtworkStore(string root, ILogger? logger = null)
    {
        _root = Path.Combine(root, "artwork");
        _deleted = Path.Combine(root, "deleted");
        _logger = logger;
    }

    /// <summary>Gets the lock that serialises artwork-changing saves (staging commits, pruning), so a save never prunes another save's new file.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    [GeneratedRegex("^(poster|backdrop)-[0-9a-f]{12}\\.(jpg|png|webp)$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex TokenPattern();

    /// <summary>Checks a client-supplied file name. It is never used to store anything; unsafe names are refused so an upload cannot even try to smuggle a path.</summary>
    /// <param name="fileName">Name as sent, or null.</param>
    public static void ValidateFileName(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) { return; }
        if (fileName.Length > 255 || fileName.Any(char.IsControl) || fileName.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|', '\0']) >= 0 || fileName.Contains("..", StringComparison.Ordinal) || fileName.StartsWith('.'))
        {
            throw new FranchiseException(FranchiseError.Invalid, "The file name is not safe (no folders, control characters or leading dots).");
        }
    }

    /// <summary>Validates an upload and holds it under a random token until a save commits it. Referenced by nothing, so nothing displayed changes.</summary>
    /// <param name="data">The file.</param>
    /// <returns>The token and what the image is.</returns>
    public (string Token, ImageInfo Info) Stage(byte[] data)
    {
        var info = ImageInspector.Inspect(data);
        var staging = Path.Combine(_root, "_staging");
        Directory.CreateDirectory(staging);
        PruneStaging(staging);
        if (Directory.EnumerateFiles(staging).Count() >= MaxStaged) { throw new FranchiseException(FranchiseError.Invalid, "Too many uploads are waiting; save or cancel your changes and try again in a few minutes."); }
        var token = Guid.NewGuid().ToString("N");
        FranchiseStore.WriteAtomic(Path.Combine(staging, token + "." + info.Extension), data);
        return (token, info);
    }

    /// <summary>
    /// Turns a staged upload into the stored image of a franchise slot (content-addressed; an identical image reuses the file). The staged bytes are inspected AGAIN.
    /// The staged file is consumed only by <see cref="Release"/>, after the settings that reference the new file have been written.
    /// </summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="slot">Slot.</param>
    /// <param name="token">Token from <see cref="Stage"/>.</param>
    /// <returns>The stored image.</returns>
    public CustomImage Commit(Guid franchiseId, ArtworkSlot slot, string token)
    {
        if (!TokenPattern().IsMatch(token ?? string.Empty)) { throw new FranchiseException(FranchiseError.Invalid, "The upload reference is not valid."); }
        var stagingFolder = Path.Combine(_root, "_staging");
        var staged = (Directory.Exists(stagingFolder) ? Directory.EnumerateFiles(stagingFolder, token + ".*").FirstOrDefault() : null)
            ?? throw new FranchiseException(FranchiseError.Invalid, "The upload is no longer available (it expires after an hour). Choose the file again.");
        byte[] data;
        try { data = File.ReadAllBytes(staged); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new FranchiseException(FranchiseError.Invalid, "The upload could not be read. Choose the file again."); }
        var info = ImageInspector.Inspect(data);
        var hash = Convert.ToHexStringLower(SHA256.HashData(data));
        var name = $"{(slot == ArtworkSlot.Poster ? "poster" : "backdrop")}-{hash[..12]}.{info.Extension}";
        var image = new CustomImage(name, hash, data.Length, info.Width, info.Height, info.ContentType);
        var path = PathOf(franchiseId, image);
        // An existing file of that name is reused only if it really holds these bytes (the name carries 48 bits of the hash, not all of it) and is a plain file.
        var reuse = false;
        try { reuse = IsPlainFile(path) && new FileInfo(path).Length == data.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(data); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { reuse = false; }
        if (!reuse)
        {
            if (File.Exists(path)) { TryDelete(path); }
            FranchiseStore.WriteAtomic(path, data);
        }

        return image;
    }

    /// <summary>Discards a staged upload (after it was committed and saved, or when it is no longer wanted).</summary>
    /// <param name="token">Token.</param>
    public void Release(string token)
    {
        if (!TokenPattern().IsMatch(token ?? string.Empty)) { return; }
        var staging = Path.Combine(_root, "_staging");
        if (!Directory.Exists(staging)) { return; }
        foreach (var f in Directory.EnumerateFiles(staging, token + ".*")) { TryDelete(f); }
    }

    /// <summary>Gets the full path of a stored image. The name must be one this store generates, so nothing can point outside the franchise's folder.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="image">Image.</param>
    /// <returns>The path.</returns>
    public string PathOf(Guid franchiseId, CustomImage image)
        => !NamePattern().IsMatch(image.File) ? throw new FranchiseException(FranchiseError.Invalid, "The stored artwork name is not valid.") : Path.Combine(FolderOf(franchiseId), image.File);

    /// <summary>Gets whether the stored file is present with the size it had when it was saved (a cheap check; the bytes are validated when written, never trusted when served).</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="image">Image.</param>
    /// <returns>True if usable.</returns>
    public bool Exists(Guid franchiseId, CustomImage? image)
    {
        if (image is null || !NamePattern().IsMatch(image.File)) { return false; }
        try
        {
            var path = Path.Combine(FolderOf(franchiseId), image.File);
            return IsPlainFile(path) && new FileInfo(path).Length == image.Bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Opens a stored image for reading, or null if it is missing or unreadable (callers fall back to automatic artwork).</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="image">Image.</param>
    /// <returns>A stream, or null.</returns>
    public FileStream? Open(Guid franchiseId, CustomImage image)
    {
        if (!Exists(franchiseId, image)) { return null; }
        try { return new FileStream(PathOf(franchiseId, image), FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Reads a stored image completely and verifies it still has the recorded hash (used for export), or null if missing, unreadable or altered.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="image">Image.</param>
    /// <returns>Bytes, or null.</returns>
    public byte[]? ReadVerified(Guid franchiseId, CustomImage image)
    {
        try
        {
            if (!Exists(franchiseId, image)) { return null; }
            var data = File.ReadAllBytes(PathOf(franchiseId, image));
            return string.Equals(Convert.ToHexStringLower(SHA256.HashData(data)), image.Sha256, StringComparison.Ordinal) ? data : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Deletes every stored image of the franchise except the referenced ones. Best effort: a failure only leaves a stray file.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="referenced">Files still in use.</param>
    public void Prune(Guid franchiseId, IEnumerable<string> referenced)
    {
        var keep = referenced.ToHashSet(StringComparer.Ordinal);
        var folder = FolderOf(franchiseId);
        if (!Directory.Exists(folder)) { return; }
        foreach (var f in Directory.EnumerateFiles(folder))
        {
            if (!keep.Contains(Path.GetFileName(f))) { TryDelete(f); }
        }

        if (!Directory.EnumerateFileSystemEntries(folder).Any()) { TryDeleteFolder(folder); }
    }

    /// <summary>Removes a deleted franchise's artwork, keeping a copy under <c>deleted/</c> like the franchise document itself. Best effort.</summary>
    /// <param name="franchiseId">Franchise.</param>
    public void Forget(Guid franchiseId)
    {
        var folder = FolderOf(franchiseId);
        if (!Directory.Exists(folder)) { return; }
        try
        {
            Directory.CreateDirectory(_deleted);
            var target = Path.Combine(_deleted, $"artwork-{franchiseId:N}");
            if (Directory.Exists(target)) { Directory.Delete(target, true); }
            Directory.Move(folder, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(ex, "Could not move the artwork of deleted franchise {Id} aside; deleting it", franchiseId);
            TryDeleteFolder(folder);
        }
    }

    // A regular file in a regular folder: never a symbolic link or other reparse point (nothing here creates one; this refuses one that someone else did).
    private bool IsPlainFile(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.LinkTarget is not null) { return false; }
        var folder = file.Directory;
        return folder is not null && folder.LinkTarget is null;
    }

    private string FolderOf(Guid franchiseId) => Path.Combine(_root, franchiseId.ToString("N"));

    private void PruneStaging(string staging)
    {
        foreach (var f in Directory.EnumerateFiles(staging))
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > StagingLifetime) { TryDelete(f); }
        }
    }

    private void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger?.LogDebug(ex, "Could not delete {Path}", path); }
    }

    private void TryDeleteFolder(string path)
    {
        try { Directory.Delete(path, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger?.LogDebug(ex, "Could not delete {Path}", path); }
    }
}
