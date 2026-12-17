using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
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
            if (e.Item is Episode or Season or Series or MediaBrowser.Controller.Entities.Movies.Movie) { Interlocked.Increment(ref _libraryVersion); }
        }

        libraryManager.ItemAdded += Changed;
        libraryManager.ItemRemoved += Changed;
        libraryManager.ItemUpdated += Changed;

        // An account change (policy, allowed folders, parental rating) may hide episodes the cache still holds.
        userManager.OnUserUpdated += (_, _) => Interlocked.Increment(ref _libraryVersion);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid User, Guid Series), (string Version, DateTime At, IReadOnlyList<EpisodeKey> Episodes)> _indexes = new();
    private long _libraryVersion;

    /// <inheritdoc />
    public long ItemsVersion => Interlocked.Read(ref _libraryVersion);

    /// <inheritdoc />
    public IReadOnlyList<Guid> LibrariesOf(Guid userId, Guid itemId)
        => User(userId) is { } user && Visible<BaseItem>(itemId, user) is { } item
            ? _libraryManager.GetCollectionFolders(item).Select(f => f.Id).Distinct().ToList()
            : [];

    /// <inheritdoc />
    public IReadOnlyList<LibraryInfo> AllLibraries()
        => _libraryManager.GetVirtualFolders().Where(v => Guid.TryParse(v.ItemId, out _)).Select(v => new LibraryInfo(Guid.Parse(v.ItemId!), v.Name, v.Locations ?? [])).ToList();

    /// <inheritdoc />
    public bool CanAccessLibrary(Guid userId, Guid libraryId)
        => User(userId) is { } user && !user.HasPermission(PermissionKind.IsDisabled)
            && (user.HasPermission(PermissionKind.EnableAllFolders) || user.GetPreferenceValues<Guid>(PreferenceKind.EnabledFolders).Contains(libraryId));

    /// <inheritdoc />
    public bool HasPrimaryImage(Guid itemId) => _libraryManager.GetItemById(itemId)?.HasImage(ImageType.Primary) == true;

    /// <inheritdoc />
    public string? OverviewOf(Guid itemId) => _libraryManager.GetItemById(itemId)?.Overview is { } overview && !string.IsNullOrWhiteSpace(overview) ? overview : null;

    /// <inheritdoc />
    public bool HasBackdrop(Guid itemId) => _libraryManager.GetItemById(itemId)?.HasImage(ImageType.Backdrop) == true;

    /// <inheritdoc />
    public IReadOnlySet<Guid> VisibleIds(Guid userId, IEnumerable<Guid> itemIds)
        => User(userId) is { } user ? itemIds.Where(id => Visible<BaseItem>(id, user) is not null).ToHashSet() : new HashSet<Guid>();

    /// <inheritdoc />
    public string IndexRevision(Guid userId) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Interlocked.Read(ref _libraryVersion)}.{(User(userId) is { } user ? AccessOf(user) : "x")}");

    // What decides which episodes a user may see. Events can be missed (a policy change need not raise one), so the cache
    // also checks this fingerprint of the account's access settings on every use.
    private static string AccessOf(User user)
    {
        static string List<T>(IEnumerable<T> values) => string.Join(',', values.Select(v => v?.ToString()).OrderBy(v => v, StringComparer.Ordinal));
        var text = string.Join(
            '|',
            user.HasPermission(PermissionKind.IsDisabled),
            user.HasPermission(PermissionKind.EnableAllFolders),
            user.MaxParentalRatingScore,
            user.MaxParentalRatingSubScore,
            List(user.GetPreferenceValues<Guid>(PreferenceKind.EnabledFolders)),
            List(user.GetPreferenceValues<string>(PreferenceKind.BlockedTags)),
            List(user.GetPreferenceValues<string>(PreferenceKind.AllowedTags)),
            List(user.GetPreferenceValues<UnratedItem>(PreferenceKind.BlockUnratedItems)));
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)).AsSpan(0, 6));
    }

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
    public IReadOnlyDictionary<Guid, ItemLabel> Labels(Guid userId, IReadOnlyList<Guid> itemIds)
    {
        var result = new Dictionary<Guid, ItemLabel>();
        if (User(userId) is not { } user)
        {
            return result;
        }

        foreach (var id in itemIds.Distinct())
        {
            if (Visible<BaseItem>(id, user) is { } item)
            {
                result[id] = new ItemLabel(item.Name ?? string.Empty, (item as Episode)?.SeriesName, item.GetBaseItemKind().ToString());
            }
        }

        return result;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<Guid, DateFacts> DateFactsOf(Guid userId, IReadOnlyList<Guid> itemIds)
    {
        var result = new Dictionary<Guid, DateFacts>();
        if (User(userId) is not { } user)
        {
            return result;
        }

        foreach (var id in itemIds.Distinct())
        {
            if (Visible<BaseItem>(id, user) is { } item)
            {
                var episode = item as Episode;
                var file = string.IsNullOrEmpty(item.Path) || item.IsFolder ? null : System.IO.Path.GetFileName(item.Path);
                result[id] = new DateFacts(item.Name ?? string.Empty, episode?.SeriesName, episode?.SeriesId, item.GetBaseItemKind().ToString(), item.PremiereDate, file, episode?.IndexNumberEnd);
            }
        }

        return result;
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

        var version = IndexRevision(userId);
        if (_indexes.TryGetValue((userId, seriesId), out var cached) && cached.Version == version && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(10))
        {
            return cached.Episodes;
        }

        var query = Under(user, seriesId, BaseItemKind.Episode);
        query.IsVirtualItem = false;
        query.EnableTotalRecordCount = false;
        query.DtoOptions = new DtoOptions(false) { EnableImages = false, EnableUserData = false };
        IReadOnlyList<EpisodeKey> index = _libraryManager.GetItemList(query).OfType<Episode>()
            .Select(e => new EpisodeKey(e.Id, e.SeasonId, e.ParentIndexNumber, e.IndexNumber, e.PremiereDate, e.IndexNumberEnd))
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
