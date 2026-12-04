using System.Text;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.IO;

namespace Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;

/// <summary>BoxSet operations through Jellyfin's collection and library managers.</summary>
public sealed class JellyfinCollectionGateway : ICollectionGateway
{
    private const int MaxNameBytes = 150;

    private readonly ILibraryManager _libraryManager;
    private readonly ICollectionManager _collectionManager;
    private readonly IFileSystem _fileSystem;
    private readonly string _collectionsPath;

    /// <summary>Initializes a new instance of the <see cref="JellyfinCollectionGateway"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="collectionManager">Collection manager.</param>
    /// <param name="fileSystem">File system.</param>
    /// <param name="paths">Server paths.</param>
    public JellyfinCollectionGateway(ILibraryManager libraryManager, ICollectionManager collectionManager, IFileSystem fileSystem, IApplicationPaths paths)
    {
        _libraryManager = libraryManager;
        _collectionManager = collectionManager;
        _fileSystem = fileSystem;
        _collectionsPath = Path.GetFullPath(Path.Combine(paths.DataPath, "collections"));
    }

    /// <inheritdoc />
    public CollectionState? Get(Guid id)
        => id != Guid.Empty && _libraryManager.GetItemById(id) is BoxSet boxSet ? State(boxSet) : null;

    /// <inheritdoc />
    public IReadOnlyList<CollectionState> FindByMarker(string marker)
        => _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.BoxSet],
            HasAnyProviderIds = new Dictionary<string, string[]> { [FranchiseExternalId.ProviderKey] = [marker] },
            Recursive = true,
            GroupByPresentationUniqueKey = false
        })
            .OfType<BoxSet>()
            .Select(State)
            .Where(s => s.Marker == marker)
            .ToList();

    /// <inheritdoc />
    public Guid PlannedId(string name, string marker) => _libraryManager.GetNewItemId(PlannedPath(name, marker), typeof(BoxSet));

    /// <inheritdoc />
    public async Task<Guid> CreateAsync(string name, string marker)
    {
        var folderName = FolderName(name, marker);
        var path = PlannedPath(name, marker);
        if (_libraryManager.FindByPath(path, true) is not null)
        {
            throw new FranchiseException(FranchiseError.Conflict, "A collection already occupies the franchise's folder.");
        }

        var created = await _collectionManager.CreateCollectionAsync(new CollectionCreationOptions
        {
            Name = folderName,
            IsLocked = true,
            ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [FranchiseExternalId.ProviderKey] = marker }
        }).ConfigureAwait(false);

        await RenameAsync(created.Id, name).ConfigureAwait(false);
        return created.Id;
    }

    /// <inheritdoc />
    public Task AddAsync(Guid id, IReadOnlyList<Guid> itemIds) => _collectionManager.AddToCollectionAsync(id, itemIds);

    /// <inheritdoc />
    public Task RemoveAsync(Guid id, IReadOnlyList<Guid> itemIds) => _collectionManager.RemoveFromCollectionAsync(id, itemIds);

    /// <inheritdoc />
    public async Task RenameAsync(Guid id, string name)
    {
        var boxSet = Require(id);
        boxSet.Name = name;
        await boxSet.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task DeleteAsync(Guid id)
    {
        var boxSet = Require(id);

        // Deleting removes the item's folder, so refuse anything outside the server's collections folder.
        if (!IsManaged(boxSet))
        {
            throw new FranchiseException(FranchiseError.Conflict, "Refusing to delete a collection outside the collections folder.");
        }

        _libraryManager.DeleteItem(boxSet, new DeleteOptions { DeleteFileLocation = true }, true);
        return Task.CompletedTask;
    }

    // Jellyfin derives a collection's folder, and so its ID, from the name. Creating a second collection
    // with an existing name would overwrite that one, so the folder name carries the franchise ID.
    private static string FolderName(string name, string marker) => $"{Truncate(name)} [fo-{marker}]";

    private static string Truncate(string name)
    {
        var builder = new StringBuilder();
        var bytes = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            bytes += rune.Utf8SequenceLength;
            if (bytes > MaxNameBytes)
            {
                break;
            }

            builder.Append(rune.ToString());
        }

        return builder.ToString();
    }

    // Mirrors CollectionManager.CreateCollectionAsync.
    private string PlannedPath(string name, string marker)
        => Path.Combine(_collectionsPath, _fileSystem.GetValidFilename(FolderName(name, marker)) + " [boxset]");

    private BoxSet Require(Guid id)
        => _libraryManager.GetItemById(id) as BoxSet ?? throw new FranchiseException(FranchiseError.Conflict, "The collection no longer exists.");

    private bool IsManaged(BoxSet boxSet)
        => !string.IsNullOrEmpty(boxSet.Path)
            && string.Equals(Path.GetDirectoryName(Path.GetFullPath(boxSet.Path)), _collectionsPath, StringComparison.Ordinal);

    private CollectionState State(BoxSet boxSet) => new(
        boxSet.Id,
        boxSet.Name,
        boxSet.ProviderIds.GetValueOrDefault(FranchiseExternalId.ProviderKey),
        IsManaged(boxSet),
        boxSet.LinkedChildren.Where(c => c.ItemId.HasValue).Select(c => c.ItemId!.Value).ToList(),
        IsInLibrary(boxSet));

    // Mirrors how Jellyfin scopes a library listing: to the physical folders the library is linked to. A library
    // that contains the path but is not yet linked to its folder shows nothing, so the path alone is not enough.
    private bool IsInLibrary(BoxSet boxSet)
        => boxSet.GetTopParent() is { } top
            && _libraryManager.GetCollectionFolders(boxSet).OfType<CollectionFolder>().Any(f => f.PhysicalFolderIds.Contains(top.Id));
}
