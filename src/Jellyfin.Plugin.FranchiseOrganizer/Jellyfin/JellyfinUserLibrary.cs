using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using User = Jellyfin.Database.Implementations.Entities.User;

namespace Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;

/// <summary>User-scoped access. Titles, artwork and user data come straight from Jellyfin.</summary>
public sealed class JellyfinUserLibrary : IUserLibrary
{
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IDtoService _dtoService;

    /// <summary>Initializes a new instance of the <see cref="JellyfinUserLibrary"/> class.</summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="dtoService">DTO service.</param>
    public JellyfinUserLibrary(ILibraryManager libraryManager, IUserManager userManager, IDtoService dtoService)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _dtoService = dtoService;

        // Any change to episodes, seasons or series invalidates the cached indexes.
        void Changed(object? sender, ItemChangeEventArgs e)
        {
            if (e.Item is Episode or Season or Series) { Interlocked.Increment(ref _libraryVersion); }
        }

        libraryManager.ItemAdded += Changed;
        libraryManager.ItemRemoved += Changed;
        libraryManager.ItemUpdated += Changed;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid User, Guid Series), (long Version, DateTime At, IReadOnlyList<EpisodeKey> Episodes)> _indexes = new();
    private long _libraryVersion;

    private static DtoOptions Options => new() { Fields = [ItemFields.Overview, ItemFields.PrimaryImageAspectRatio, ItemFields.ProviderIds] };

    /// <inheritdoc />
    public bool CanSee(Guid userId, Guid itemId) => User(userId) is { } user && Visible<BaseItem>(itemId, user) is not null;

    /// <inheritdoc />
    public IReadOnlyList<BaseItemDto> Describe(Guid userId, IReadOnlyList<Guid> itemIds)
    {
        if (User(userId) is not { } user)
        {
            return [];
        }

        var items = itemIds.Select(id => Visible<BaseItem>(id, user)).OfType<BaseItem>().ToList();
        return _dtoService.GetBaseItemDtos(items, Options, user);
    }

    /// <inheritdoc />
    public QueryResult<BaseItemDto>? Seasons(Guid userId, Guid seriesId, int startIndex, int limit)
    {
        if (User(userId) is not { } user || Visible<Series>(seriesId, user) is null)
        {
            return null;
        }

        return Page(user, Under(user, seriesId, BaseItemKind.Season), startIndex, limit);
    }

    /// <inheritdoc />
    public IReadOnlyList<EpisodeKey> EpisodeIndex(Guid userId, Guid seriesId)
    {
        if (User(userId) is not { } user || Visible<Series>(seriesId, user) is null)
        {
            return [];
        }

        var version = Interlocked.Read(ref _libraryVersion);
        if (_indexes.TryGetValue((userId, seriesId), out var cached) && cached.Version == version && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(10))
        {
            return cached.Episodes;
        }

        var query = Under(user, seriesId, BaseItemKind.Episode);
        query.IsVirtualItem = false;
        query.EnableTotalRecordCount = false;
        query.DtoOptions = new DtoOptions(false) { EnableImages = false, EnableUserData = false };
        IReadOnlyList<EpisodeKey> index = _libraryManager.GetItemList(query).OfType<Episode>()
            .Select(e => new EpisodeKey(e.Id, e.SeasonId, e.ParentIndexNumber, e.IndexNumber, e.PremiereDate))
            .ToList();
        if (_indexes.Count > 256) { _indexes.Clear(); }
        _indexes[(userId, seriesId)] = (version, DateTime.UtcNow, index);
        return index;
    }

    /// <inheritdoc />
    public QueryResult<BaseItemDto>? Episodes(Guid userId, Guid seriesId, Guid seasonId, int startIndex, int limit)
    {
        if (User(userId) is not { } user
            || Visible<Series>(seriesId, user) is null
            || Visible<Season>(seasonId, user) is not { } season
            || season.SeriesId != seriesId)
        {
            return null;
        }

        var query = Under(user, seriesId, BaseItemKind.Episode);
        query.IsVirtualItem = false;
        if (season.IndexNumber is { } number)
        {
            // By number, not parent: episodes of a flat series folder have no season folder.
            query.ParentIndexNumber = number;
        }
        else
        {
            query.AncestorIds = [seasonId];
        }

        return Page(user, query, startIndex, limit);
    }

    // An ancestor query skips Jellyfin's library filter, so the series must be checked visible first.
    private static InternalItemsQuery Under(User user, Guid seriesId, BaseItemKind kind) => new(user)
    {
        AncestorIds = [seriesId],
        IncludeItemTypes = [kind],
        Recursive = true,
        OrderBy =
        [
            (ItemSortBy.ParentIndexNumber, SortOrder.Ascending),
            (ItemSortBy.IndexNumber, SortOrder.Ascending),
            (ItemSortBy.SortName, SortOrder.Ascending)
        ]
    };

    private QueryResult<BaseItemDto> Page(User user, InternalItemsQuery query, int startIndex, int limit)
    {
        query.StartIndex = startIndex;
        query.Limit = limit;
        query.EnableTotalRecordCount = true;
        query.DtoOptions = Options;
        var result = _libraryManager.GetItemsResult(query);
        return new QueryResult<BaseItemDto>(startIndex, result.TotalRecordCount, _dtoService.GetBaseItemDtos(result.Items, Options, user));
    }

    private User? User(Guid id) => id == Guid.Empty ? null : _userManager.GetUserById(id);

    private T? Visible<T>(Guid id, User user)
        where T : BaseItem
        => id == Guid.Empty ? null : _libraryManager.GetItemById<T>(id, user);
}
