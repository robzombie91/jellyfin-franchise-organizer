using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;

/// <summary>A collection's metadata through Jellyfin's provider manager, the way the Identify dialog does it.</summary>
public sealed class JellyfinCollectionMetadata : ICollectionMetadata, IDisposable
{
    /// <summary>The TheTVDB plugin's ID (jellyfin-plugin-tvdb).</summary>
    public static readonly Guid TvdbPluginId = new("a677c0da-fac5-4cde-941a-7134223f14c8");

    /// <summary>The provider key under which the TheTVDB plugin records the official lists an item is on ("123;456;").</summary>
    public const string TvdbListKey = "TvdbCollection";

    // The plugin's own copies of the franchise's artwork on its collection: "fo-poster-<hash>.jpg", "fo-backdrop-<hash>.jpg" in the collection's folder.
    private const string CopyPrefix = "fo-";
    private const long MaxImageBytes = 50L * 1024 * 1024;
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    private readonly IPluginManager? _plugins;
    private readonly ILibraryManager _libraryManager;
    private readonly IProviderManager _providerManager;
    private readonly IFileSystem _fileSystem;

    // One metadata change at a time: a refresh reads and writes the whole item.
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Initializes a new instance of the <see cref="JellyfinCollectionMetadata"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="providerManager">Provider manager.</param>
    /// <param name="fileSystem">File system.</param>
    /// <param name="plugins">Installed plugins (to know whether TheTVDB is there).</param>
    public JellyfinCollectionMetadata(ILibraryManager libraryManager, IProviderManager providerManager, IFileSystem fileSystem, IPluginManager? plugins = null)
    {
        _plugins = plugins;
        _libraryManager = libraryManager;
        _providerManager = providerManager;
        _fileSystem = fileSystem;
    }

    /// <inheritdoc />
    public CollectionMetadataState? State(Guid collectionId)
        => Find(collectionId) is { } boxSet
            ? new CollectionMetadataState(
                ExternalIds(boxSet.ProviderIds),
                string.IsNullOrWhiteSpace(boxSet.Overview) ? null : boxSet.Overview,
                HasOwnImage(boxSet, ArtworkSlot.Poster),
                HasOwnImage(boxSet, ArtworkSlot.Backdrop),
                boxSet.IsLocked)
            : null;

    /// <inheritdoc />
    public bool TvdbAvailable => _plugins?.GetPlugin(TvdbPluginId) is { IsEnabledAndSupported: true };

    /// <inheritdoc />
    public IReadOnlyList<MemberCollections> MembersOf(IEnumerable<Guid> itemIds)
    {
        var found = new List<MemberCollections>();
        foreach (var id in itemIds.Distinct())
        {
            if (_libraryManager.GetItemById(id) is not { } item) { continue; }
            var movie = item as Movie;
            var tmdb = item.ProviderIds.GetValueOrDefault(nameof(MetadataProvider.TmdbCollection));
            var lists = SplitLists(item.ProviderIds.GetValueOrDefault(TvdbListKey));
            found.Add(new MemberCollections(item.Id, movie is not null, string.IsNullOrWhiteSpace(tmdb) ? null : tmdb.Trim(), string.IsNullOrWhiteSpace(movie?.CollectionName) ? null : movie.CollectionName, lists));
        }

        return found;
    }

    /// <summary>The list IDs in a TheTVDB plugin value ("123;456;"): digits only, distinct, in order.</summary>
    /// <param name="value">The stored value.</param>
    /// <returns>The IDs.</returns>
    public static IReadOnlyList<string> SplitLists(string? value)
        => (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Length is > 0 and <= 12 && x.All(char.IsAsciiDigit)).Distinct().ToList();

    /// <inheritdoc />
    public async Task SetProviderIdAsync(Guid collectionId, string key, string? value, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var boxSet = Require(collectionId);
            var ids = new Dictionary<string, string>(boxSet.ProviderIds, StringComparer.OrdinalIgnoreCase);
            if (value is null) { if (!ids.Remove(key)) { return; } } else { ids[key] = value; }
            boxSet.ProviderIds = ids;
            await boxSet.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CollectionMatch>> SearchAsync(Guid collectionId, string name, int? year, CancellationToken cancellationToken)
    {
        var boxSet = Require(collectionId);
        var info = boxSet.GetLookupInfo();
        info.Name = name;
        info.Year = year;
        info.ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // search by name, not by the current match or the marker

        var results = await _providerManager.GetRemoteSearchResults<BoxSet, BoxSetInfo>(
            new RemoteSearchQuery<BoxSetInfo> { SearchInfo = info, ItemId = boxSet.Id, IncludeDisabledProviders = true },
            cancellationToken).ConfigureAwait(false);

        return results
            .Select(r => new CollectionMatch(r.Name, r.ProductionYear, r.ImageUrl, r.Overview, ExternalIds(r.ProviderIds), r.SearchProviderName))
            .Where(r => r.ProviderIds.Count > 0)
            .ToList();
    }

    /// <inheritdoc />
    public async Task ApplyAsync(Guid collectionId, CollectionMatch match, bool replaceImages, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var boxSet = Require(collectionId);
            var name = boxSet.Name;
            var marker = boxSet.ProviderIds.GetValueOrDefault(FranchiseExternalId.ProviderKey);

            // A locked item is skipped by every remote provider. The name stays the franchise's: the plugin renames the collection with the franchise.
            boxSet.IsLocked = false;
            if (!boxSet.LockedFields.Contains(MetadataField.Name))
            {
                boxSet.LockedFields = [.. boxSet.LockedFields, MetadataField.Name];
            }

            // The new match replaces the old one entirely; only the marker (and a TheTVDB list chosen separately) carry over.
            var list = boxSet.ProviderIds.GetValueOrDefault(TvdbListKey);
            boxSet.ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (marker is not null) { boxSet.ProviderIds[FranchiseExternalId.ProviderKey] = marker; }
            if (!string.IsNullOrEmpty(list)) { boxSet.ProviderIds[TvdbListKey] = list; }
            foreach (var (key, value) in match.ProviderIds) { boxSet.ProviderIds[key] = value; }
            var removed = RemoveCopies(boxSet); // the plugin's copies would keep the provider's images out
            await boxSet.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit | (removed ? ItemUpdateType.ImageUpdate : 0), cancellationToken).ConfigureAwait(false);

            var result = new RemoteSearchResult
            {
                Name = match.Name,
                ProductionYear = match.Year,
                ImageUrl = match.ImageUrl,
                Overview = match.Overview,
                SearchProviderName = match.Provider,
                ProviderIds = match.ProviderIds.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase)
            };

            // Exactly what Identify does (ItemLookupController.ApplySearchCriteria).
            await _providerManager.RefreshFullItem(
                boxSet,
                new MetadataRefreshOptions(new DirectoryService(_fileSystem))
                {
                    MetadataRefreshMode = MetadataRefreshMode.FullRefresh,
                    ImageRefreshMode = MetadataRefreshMode.FullRefresh,
                    ReplaceAllMetadata = true,
                    ReplaceAllImages = replaceImages,
                    SearchResult = result,
                    RemoveOldMetadata = true
                },
                cancellationToken).ConfigureAwait(false);

            await Restore(collectionId, name, marker, cancellationToken, list).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task RefreshAsync(Guid collectionId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var boxSet = Require(collectionId);
            if (!ExternalIds(boxSet.ProviderIds).Keys.Any(k => !string.Equals(k, TvdbListKey, StringComparison.OrdinalIgnoreCase)))
            {
                // Without a match, a refresh would search by name and could pick any collection with a similar one.
                throw new FranchiseException(FranchiseError.Conflict, "The collection has no metadata match to refresh; find a match first.");
            }

            var name = boxSet.Name;
            var list = boxSet.ProviderIds.GetValueOrDefault(TvdbListKey);
            var marker = boxSet.ProviderIds.GetValueOrDefault(FranchiseExternalId.ProviderKey);
            var removed = RemoveCopies(boxSet); // the plugin's copies would keep the provider's images out
            if (boxSet.IsLocked || removed)
            {
                boxSet.IsLocked = false;
                await boxSet.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit | (removed ? ItemUpdateType.ImageUpdate : 0), cancellationToken).ConfigureAwait(false);
            }

            await _providerManager.RefreshFullItem(
                boxSet,
                new MetadataRefreshOptions(new DirectoryService(_fileSystem))
                {
                    MetadataRefreshMode = MetadataRefreshMode.FullRefresh,
                    ImageRefreshMode = MetadataRefreshMode.FullRefresh,
                    ReplaceAllMetadata = true,
                    ReplaceAllImages = false
                },
                cancellationToken).ConfigureAwait(false);

            await Restore(collectionId, name, marker, cancellationToken, list).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task ForgetAsync(Guid collectionId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var boxSet = Require(collectionId);
            var marker = boxSet.ProviderIds.GetValueOrDefault(FranchiseExternalId.ProviderKey);
            boxSet.ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (marker is not null) { boxSet.ProviderIds[FranchiseExternalId.ProviderKey] = marker; }
            boxSet.Overview = null;
            boxSet.IsLocked = true;

            // Image files are deleted only where Jellyfin keeps the collection's own files; anything else is only unlinked.
            var images = boxSet.ImageInfos.ToList();
            foreach (var image in images.Where(i => i.IsLocalFile && !string.IsNullOrEmpty(i.Path) && IsOwnFile(boxSet, i.Path)))
            {
                try { _fileSystem.DeleteFile(image.Path); }
                catch (IOException) { /* the link goes anyway; a leftover file is harmless */ }
            }

            boxSet.RemoveImages(images);
            await boxSet.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit | ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public ArtworkFile? ItemImage(Guid itemId, ArtworkSlot slot)
    {
        if (itemId == Guid.Empty || _libraryManager.GetItemById(itemId) is not { } item || item.GetImageInfo(TypeOf(slot), 0) is not { } image) { return null; }
        if (!image.IsLocalFile || string.IsNullOrEmpty(image.Path) || !ImageExtensions.Contains(Path.GetExtension(image.Path).ToLowerInvariant())) { return null; }
        var file = new FileInfo(image.Path);
        return file.Exists && file.Length is > 0 and <= MaxImageBytes ? new ArtworkFile(file.FullName, $"{item.Id:N}|{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}") : null;
    }

    /// <inheritdoc />
    public async Task<bool> SetArtworkAsync(Guid collectionId, ArtworkSlot slot, ArtworkFile? file, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Find(collectionId) is not { } boxSet || string.IsNullOrEmpty(boxSet.ContainingFolderPath) || !Directory.Exists(boxSet.ContainingFolderPath)) { return false; }
            var type = TypeOf(slot);
            var current = boxSet.GetImageInfo(type, 0);
            if (current is not null && !IsCopy(boxSet, current)) { return false; } // the collection's own image (a match's, or the administrator's) stays

            var source = file is not null && ImageExtensions.Contains(Path.GetExtension(file.Path).ToLowerInvariant()) && new FileInfo(file.Path) is { Exists: true, Length: > 0 and <= MaxImageBytes } ? file : null;
            var name = source is null ? null : CopyName(slot, source);
            if (current is null && name is null) { return false; }
            if (current is not null && name is not null && string.Equals(Path.GetFileName(current.Path), name, StringComparison.OrdinalIgnoreCase) && File.Exists(current.Path)) { return false; }
            var previous = current?.Path; // SetImage updates the existing entry in place, so remember the old file now

            if (source is not null)
            {
                var target = Path.Combine(boxSet.ContainingFolderPath, name!);
                var temporary = target + ".tmp";
                File.Copy(source.Path, temporary, true);
                File.Move(temporary, target, true);
                boxSet.SetImage(new ItemImageInfo { Path = target, Type = type, DateModified = File.GetLastWriteTimeUtc(target) }, 0);
            }
            else
            {
                boxSet.RemoveImage(current!);
            }

            if (previous is not null && !string.Equals(previous, boxSet.GetImageInfo(type, 0)?.Path, StringComparison.OrdinalIgnoreCase)) { DeleteQuietly(previous); }
            await _libraryManager.UpdateImagesAsync(boxSet, true).ConfigureAwait(false);
            await boxSet.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Whether a file name is one of the plugin's copies of a franchise's artwork.</summary>
    /// <param name="fileName">File name.</param>
    /// <param name="slot">Poster or backdrop.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsCopyName(string? fileName, ArtworkSlot slot)
        => fileName is not null && fileName.StartsWith($"{CopyPrefix}{SlotName(slot)}-", StringComparison.OrdinalIgnoreCase);

    /// <summary>The file name of the plugin's copy of an image: the slot and a hash of the image's key, with the image's own extension.</summary>
    /// <param name="slot">Poster or backdrop.</param>
    /// <param name="file">The image.</param>
    /// <returns>The file name.</returns>
    public static string CopyName(ArtworkSlot slot, ArtworkFile file)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Key)))[..16].ToLowerInvariant();
        var extension = Path.GetExtension(file.Path).ToLowerInvariant();
        return $"{CopyPrefix}{SlotName(slot)}-{hash}{(extension == ".jpeg" ? ".jpg" : extension)}";
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private static ImageType TypeOf(ArtworkSlot slot) => slot == ArtworkSlot.Poster ? ImageType.Primary : ImageType.Backdrop;

    private static string SlotName(ArtworkSlot slot) => slot == ArtworkSlot.Poster ? "poster" : "backdrop";

    private void DeleteQuietly(string? path)
    {
        if (string.IsNullOrEmpty(path)) { return; }
        try { _fileSystem.DeleteFile(path); }
        catch (IOException) { /* a leftover file is harmless */ }
        catch (UnauthorizedAccessException) { /* the same */ }
    }

    // A copy the plugin made: a local file in the collection's own folder, named as the plugin names them.
    private bool IsCopy(BoxSet boxSet, ItemImageInfo image)
        => image.IsLocalFile && !string.IsNullOrEmpty(image.Path) && IsOwnFile(boxSet, image.Path)
            && (IsCopyName(Path.GetFileName(image.Path), ArtworkSlot.Poster) || IsCopyName(Path.GetFileName(image.Path), ArtworkSlot.Backdrop));

    private bool HasOwnImage(BoxSet boxSet, ArtworkSlot slot) => boxSet.GetImageInfo(TypeOf(slot), 0) is { } image && !IsCopy(boxSet, image);

    // Removes (and deletes) the plugin's copies, so a metadata refresh can download the provider's images. The caller saves the item.
    private bool RemoveCopies(BoxSet boxSet)
    {
        var copies = boxSet.ImageInfos.Where(i => IsCopy(boxSet, i)).ToList();
        if (copies.Count == 0) { return false; }
        boxSet.RemoveImages(copies);
        foreach (var copy in copies) { DeleteQuietly(copy.Path); }
        return true;
    }

    // Provider IDs other than the franchise's marker, without empty values.
    private static Dictionary<string, string> ExternalIds(IReadOnlyDictionary<string, string>? ids)
        => (ids ?? new Dictionary<string, string>())
            .Where(p => !string.Equals(p.Key, FranchiseExternalId.ProviderKey, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(p.Value))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);

    // After a refresh: the franchise's name and marker must still be on the collection (the projector finds the collection by its marker).
    private async Task Restore(Guid collectionId, string name, string? marker, CancellationToken cancellationToken, string? list = null)
    {
        if (Find(collectionId) is not { } after) { return; }
        var changed = false;
        if (!string.Equals(after.Name, name, StringComparison.Ordinal)) { after.Name = name; changed = true; }
        if (marker is not null && !string.Equals(after.ProviderIds.GetValueOrDefault(FranchiseExternalId.ProviderKey), marker, StringComparison.Ordinal))
        {
            after.ProviderIds[FranchiseExternalId.ProviderKey] = marker;
            changed = true;
        }

        if (!string.IsNullOrEmpty(list) && !string.Equals(after.ProviderIds.GetValueOrDefault(TvdbListKey), list, StringComparison.Ordinal))
        {
            after.ProviderIds[TvdbListKey] = list;
            changed = true;
        }

        if (changed) { await after.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false); }
    }

    private bool IsOwnFile(BoxSet boxSet, string path)
        => (!string.IsNullOrEmpty(boxSet.ContainingFolderPath) && _fileSystem.ContainsSubPath(boxSet.ContainingFolderPath, path))
            || _fileSystem.ContainsSubPath(boxSet.GetInternalMetadataPath(), path);

    private BoxSet? Find(Guid id) => id == Guid.Empty ? null : _libraryManager.GetItemById(id) as BoxSet;

    private BoxSet Require(Guid id) => Find(id) ?? throw new FranchiseException(FranchiseError.Conflict, "The collection no longer exists.");
}
