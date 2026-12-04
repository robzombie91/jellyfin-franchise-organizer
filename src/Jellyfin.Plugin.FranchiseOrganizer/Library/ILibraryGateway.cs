using Jellyfin.Plugin.FranchiseOrganizer.Model;

namespace Jellyfin.Plugin.FranchiseOrganizer.Library;

/// <summary>What the resolver needs to know about a library item.</summary>
/// <param name="Id">Item ID.</param>
/// <param name="Kind">Kind.</param>
/// <param name="Name">Name.</param>
/// <param name="Path">Path.</param>
/// <param name="ProviderIds">Identity provider IDs only.</param>
/// <param name="Year">Production year.</param>
public sealed record MediaItem(Guid Id, MediaKind Kind, string Name, string? Path, IReadOnlyDictionary<string, string> ProviderIds, int? Year)
{
    /// <summary>Provider keys that identify a work. Others, such as TmdbCollection, are shared between items.</summary>
    public static readonly IReadOnlyList<string> IdentityProviders = ["Tmdb", "Tvdb", "Imdb"];

    /// <summary>Captures a durable reference to this item.</summary>
    /// <returns>The reference.</returns>
    public MediaRef ToRef() => new()
    {
        Kind = Kind,
        LastItemId = Id,
        Path = Path,
        ProviderIds = ProviderIds,
        Title = Name,
        Year = Year
    };
}

/// <summary>Server-wide library lookups, with no user filtering. Never expose results without a visibility check.</summary>
public interface ILibraryGateway
{
    /// <summary>Gets a series, movie or episode.</summary>
    /// <param name="id">Item ID.</param>
    /// <returns>The item or null.</returns>
    MediaItem? GetById(Guid id);

    /// <summary>Gets every item of a kind carrying any of the provider IDs, without collapsing duplicates.</summary>
    /// <param name="kind">Kind.</param>
    /// <param name="providerIds">Provider IDs.</param>
    /// <returns>All matches.</returns>
    IReadOnlyList<MediaItem> FindByProviderIds(MediaKind kind, IReadOnlyDictionary<string, string> providerIds);

    /// <summary>Gets every item of a kind at a path.</summary>
    /// <param name="kind">Kind.</param>
    /// <param name="path">Exact path.</param>
    /// <returns>All matches.</returns>
    IReadOnlyList<MediaItem> FindByPath(MediaKind kind, string path);

    /// <summary>The library location containing a path, from server configuration only. Touches no media.</summary>
    /// <param name="path">Path.</param>
    /// <returns>Location, or null if no library contains the path.</returns>
    string? FindLocation(string path);

    /// <summary>
    /// Whether a library location exists and is not empty. Reads storage and may block indefinitely on a
    /// hung mount, so call it only through <see cref="LocationProbe"/>.
    /// </summary>
    /// <param name="location">Library location.</param>
    /// <returns>True if readable.</returns>
    bool IsLocationReadable(string location);
}
