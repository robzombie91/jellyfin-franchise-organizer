using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.FranchiseOrganizer.Library;

/// <summary>Library access as one user (D-012). Every method applies that user's restrictions.</summary>
public interface IUserLibrary
{
    /// <summary>Whether the user may see an item.</summary>
    /// <param name="userId">User.</param>
    /// <param name="itemId">Item.</param>
    /// <returns>True if visible. False for unknown users or items.</returns>
    bool CanSee(Guid userId, Guid itemId);

    /// <summary>The libraries (top-level library folders) an item the user can see belongs to.</summary>
    /// <param name="userId">User.</param>
    /// <param name="itemId">Item.</param>
    /// <returns>Library IDs; empty if the item is not visible or in no library.</returns>
    IReadOnlyList<Guid> LibrariesOf(Guid userId, Guid itemId);

    /// <summary>The libraries that exist now, read from Jellyfin's library definitions (not from cached items, which outlive a deleted or renamed library).</summary>
    /// <returns>The libraries.</returns>
    IReadOnlyList<LibraryInfo> AllLibraries();

    /// <summary>Whether the user's account may open a library (all folders enabled, or the library is among their enabled folders).</summary>
    /// <param name="userId">User.</param>
    /// <param name="libraryId">Library.</param>
    /// <returns>True if the user may use it.</returns>
    bool CanAccessLibrary(Guid userId, Guid libraryId);

    /// <summary>Whether the item has a primary image.</summary>
    /// <param name="itemId">Item.</param>
    /// <returns>True if it has one.</returns>
    bool HasPrimaryImage(Guid itemId);

    /// <summary>Whether the item has a backdrop image.</summary>
    /// <param name="itemId">Item.</param>
    /// <returns>True if it has one.</returns>
    bool HasBackdrop(Guid itemId);

    /// <summary>The item's description (overview), if it has one.</summary>
    /// <param name="itemId">Item.</param>
    /// <returns>The description, or null.</returns>
    string? OverviewOf(Guid itemId) => null;

    /// <summary>The subset of items the user may see, checked live (nothing cached).</summary>
    /// <param name="userId">User.</param>
    /// <param name="itemIds">Items.</param>
    /// <returns>The visible ones.</returns>
    IReadOnlySet<Guid> VisibleIds(Guid userId, IEnumerable<Guid> itemIds);

    /// <summary>Gets a counter that changes when series, seasons, episodes or movies are added, removed or updated.</summary>
    long ItemsVersion { get; }

    /// <summary>
    /// A token for the state of the user's library index: it changes when episodes, seasons or series change and when the
    /// user's access changes. Pages built before and after a change cannot be mixed (D-034).
    /// </summary>
    /// <param name="userId">User.</param>
    /// <returns>An opaque string.</returns>
    string IndexRevision(Guid userId);

    /// <summary>Native item DTOs, including user data, for the visible items only.</summary>
    /// <param name="userId">User.</param>
    /// <param name="itemIds">Items.</param>
    /// <returns>DTOs in request order.</returns>
    IReadOnlyList<BaseItemDto> Describe(Guid userId, IReadOnlyList<Guid> itemIds);

    /// <summary>Names of the items the user can see, without user data or a full DTO (for search outlines over a whole timeline). Items the user cannot see are left out.</summary>
    /// <param name="userId">User.</param>
    /// <param name="itemIds">Items.</param>
    /// <returns>Name, series name (episodes) and kind per visible item.</returns>
    IReadOnlyDictionary<Guid, ItemLabel> Labels(Guid userId, IReadOnlyList<Guid> itemIds);

    /// <summary>Date facts of the items the user can see (date diagnostics, Phase 9.4.2). Items the user cannot see are left out. Reads only; never refreshes metadata.</summary>
    /// <param name="userId">User.</param>
    /// <param name="itemIds">Items (episodes, films, series).</param>
    /// <returns>Facts per visible item.</returns>
    IReadOnlyDictionary<Guid, DateFacts> DateFactsOf(Guid userId, IReadOnlyList<Guid> itemIds);

    /// <summary>One page of a series' seasons.</summary>
    /// <param name="userId">User.</param>
    /// <param name="seriesId">Series.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>The page, or null if the series is not visible.</returns>
    QueryResult<BaseItemDto>? Seasons(Guid userId, Guid seriesId, int startIndex, int limit);

    /// <summary>Every episode of a series the user can see, with only what ordering needs. Cached briefly.</summary>
    /// <param name="userId">User.</param>
    /// <param name="seriesId">Series.</param>
    /// <returns>Episodes in season and episode order; empty if the series is not visible.</returns>
    IReadOnlyList<EpisodeKey> EpisodeIndex(Guid userId, Guid seriesId);

    /// <summary>One page of a season's episodes.</summary>
    /// <param name="userId">User.</param>
    /// <param name="seriesId">Series.</param>
    /// <param name="seasonId">Season, which must belong to the series.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>The page, or null if the season is not visible or not part of the series.</returns>
    QueryResult<BaseItemDto>? Episodes(Guid userId, Guid seriesId, Guid seasonId, int startIndex, int limit);
}

/// <summary>What date diagnostics need to know about one item (Phase 9.4.2). Administrators only; the file name is the bare name, never a directory.</summary>
/// <param name="Name">Item name.</param>
/// <param name="SeriesName">Series name (episodes).</param>
/// <param name="SeriesId">Series item (episodes).</param>
/// <param name="Type">Jellyfin item kind.</param>
/// <param name="PremiereDate">Jellyfin's premiere date, as stored.</param>
/// <param name="FileName">The media file's name without any directory, or null.</param>
/// <param name="EpisodeEnd">Last episode number of a multi-episode file.</param>
public sealed record DateFacts(string Name, string? SeriesName, Guid? SeriesId, string Type, DateTime? PremiereDate, string? FileName, int? EpisodeEnd);

/// <summary>A light description of an item, for searching.</summary>
/// <param name="Name">Item name.</param>
/// <param name="SeriesName">Series of an episode, else null.</param>
/// <param name="Type">Jellyfin item kind (Episode, Movie, Video...).</param>
public sealed record ItemLabel(string Name, string? SeriesName, string Type);
