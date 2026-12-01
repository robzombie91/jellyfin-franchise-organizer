using Jellyfin.Data.Enums;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;

/// <summary>Library lookups through <see cref="ILibraryManager"/>.</summary>
public sealed class JellyfinLibraryGateway : ILibraryGateway
{
    private readonly ILibraryManager _libraryManager;

    /// <summary>Initializes a new instance of the <see cref="JellyfinLibraryGateway"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    public JellyfinLibraryGateway(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <inheritdoc />
    public MediaItem? GetById(Guid id)
        => id == Guid.Empty ? null : Map(_libraryManager.GetItemById(id));

    /// <inheritdoc />
    public IReadOnlyList<MediaItem> FindByProviderIds(MediaKind kind, IReadOnlyDictionary<string, string> providerIds)
    {
        if (providerIds.Count == 0)
        {
            return [];
        }

        var query = Query(kind);
        query.HasAnyProviderIds = providerIds.ToDictionary(p => p.Key, p => new[] { p.Value });
        return Run(query);
    }

    /// <inheritdoc />
    public IReadOnlyList<MediaItem> FindByPath(MediaKind kind, string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return [];
        }

        var query = Query(kind);
        query.Path = path;
        return Run(query);
    }

    /// <inheritdoc />
    public LocationState GetLocationState(string path)
    {
        var location = _libraryManager.GetVirtualFolders()
            .SelectMany(f => f.Locations)
            .FirstOrDefault(l => path.StartsWith(l.TrimEnd('/', '\\') + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal));
        if (location is null)
        {
            return LocationState.Available;
        }

        try
        {
            // Read-only check. Jellyfin likewise treats an empty library location as inaccessible.
            return Directory.Exists(location) && Directory.EnumerateFileSystemEntries(location).Any()
                ? LocationState.Available
                : LocationState.Unavailable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return LocationState.Unavailable;
        }
    }

    // Grouping must be off: by default Jellyfin collapses duplicates, which would hide an ambiguity (D-011).
    private static InternalItemsQuery Query(MediaKind kind) => new()
    {
        IncludeItemTypes = [kind switch { MediaKind.Series => BaseItemKind.Series, MediaKind.Movie => BaseItemKind.Movie, _ => BaseItemKind.Episode }],
        Recursive = true,
        IsVirtualItem = false,
        GroupByPresentationUniqueKey = false
    };

    private static MediaItem? Map(BaseItem? item)
    {
        MediaKind? kind = item switch
        {
            Series => MediaKind.Series,
            Movie => MediaKind.Movie,
            Episode => MediaKind.Episode,
            _ => null
        };
        if (item is null || kind is null || item.IsVirtualItem)
        {
            return null;
        }

        var providerIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in MediaItem.IdentityProviders)
        {
            if (item.ProviderIds.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                providerIds[key] = value;
            }
        }

        return new MediaItem(item.Id, kind.Value, item.Name, item.Path, providerIds, item.ProductionYear);
    }

    private IReadOnlyList<MediaItem> Run(InternalItemsQuery query)
        => _libraryManager.GetItemList(query).Select(Map).OfType<MediaItem>().ToList();
}
