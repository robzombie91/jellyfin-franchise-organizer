using Jellyfin.Plugin.FranchiseOrganizer.Storage;

namespace Jellyfin.Plugin.FranchiseOrganizer.Projection;

/// <summary>One result of a metadata search for a collection, as a metadata provider (TMDB) returned it.</summary>
/// <param name="Name">The collection's name at the provider.</param>
/// <param name="Year">Its year, if the provider gives one.</param>
/// <param name="ImageUrl">The provider's poster for it, if any.</param>
/// <param name="Overview">The provider's description, if any.</param>
/// <param name="ProviderIds">The provider IDs that identify it (for example Tmdb).</param>
/// <param name="Provider">The provider that found it.</param>
public record CollectionMatch(string? Name, int? Year, string? ImageUrl, string? Overview, IReadOnlyDictionary<string, string> ProviderIds, string? Provider);

/// <summary>What Jellyfin's own metadata currently holds for a franchise's collection.</summary>
/// <param name="ProviderIds">The collection's provider IDs, the franchise's own marker left out.</param>
/// <param name="Overview">The collection's description.</param>
/// <param name="HasPoster">Whether the collection has a poster.</param>
/// <param name="HasBackdrop">Whether the collection has a backdrop.</param>
/// <param name="Locked">Whether Jellyfin's metadata refresh skips the collection.</param>
public record CollectionMetadataState(IReadOnlyDictionary<string, string> ProviderIds, string? Overview, bool HasPoster, bool HasBackdrop, bool Locked);

/// <summary>The collections a library item belongs to, as its own metadata says (set by the TMDB and TheTVDB metadata providers).</summary>
/// <param name="ItemId">The item.</param>
/// <param name="IsMovie">Whether it is a movie (TMDB records collections for movies only).</param>
/// <param name="TmdbCollectionId">The TMDB collection the movie belongs to, if any.</param>
/// <param name="TmdbCollectionName">That collection's name, if known.</param>
/// <param name="TvdbListIds">The official TheTVDB lists the item is on (TheTVDB plugin only).</param>
public record MemberCollections(Guid ItemId, bool IsMovie, string? TmdbCollectionId, string? TmdbCollectionName, IReadOnlyList<string> TvdbListIds);

/// <summary>An image file on the server the plugin can copy onto a franchise's collection.</summary>
/// <param name="Path">The file.</param>
/// <param name="Key">Changes whenever the image does (its item, file and date, or an upload's hash); the copy is replaced when it changes.</param>
public record ArtworkFile(string Path, string Key);

/// <summary>
/// Jellyfin's own metadata for a collection (BoxSet): the Identify flow an administrator uses on a hand-made collection. The plugin creates its collections
/// locked, so Jellyfin never matches them by name on its own; matching one unlocks it and pins its provider IDs, so refreshes keep to that match.
/// </summary>
public interface ICollectionMetadata
{
    /// <summary>The collection's metadata, or null if it does not exist.</summary>
    /// <param name="collectionId">Collection.</param>
    /// <returns>The state.</returns>
    CollectionMetadataState? State(Guid collectionId);

    /// <summary>Searches the metadata providers for collections, as Identify does.</summary>
    /// <param name="collectionId">Collection the search is for.</param>
    /// <param name="name">Name to search for.</param>
    /// <param name="year">Optional year.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The results, best first.</returns>
    Task<IReadOnlyList<CollectionMatch>> SearchAsync(Guid collectionId, string name, int? year, CancellationToken cancellationToken);

    /// <summary>
    /// Matches the collection to a search result and downloads its metadata and images, replacing what the collection had. The collection keeps its name
    /// (locked against the provider) and the franchise's marker.
    /// </summary>
    /// <param name="collectionId">Collection.</param>
    /// <param name="match">The chosen result.</param>
    /// <param name="replaceImages">Whether to replace images the collection already has.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    Task ApplyAsync(Guid collectionId, CollectionMatch match, bool replaceImages, CancellationToken cancellationToken);

    /// <summary>Downloads the matched collection's metadata and images again.</summary>
    /// <param name="collectionId">Collection.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    Task RefreshAsync(Guid collectionId, CancellationToken cancellationToken);

    /// <summary>Removes the match: the provider IDs (except the marker), the description and the images go, and the collection is locked again.</summary>
    /// <param name="collectionId">Collection.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    Task ForgetAsync(Guid collectionId, CancellationToken cancellationToken);

    /// <summary>Gets a value indicating whether the TheTVDB plugin is installed and running.</summary>
    bool TvdbAvailable => false;

    /// <summary>What the given library items' own metadata says about the collections they belong to. Items that no longer exist are left out.</summary>
    /// <param name="itemIds">Items (the franchise's members).</param>
    /// <returns>One entry per existing item.</returns>
    IReadOnlyList<MemberCollections> MembersOf(IEnumerable<Guid> itemIds) => [];

    /// <summary>
    /// Sets or removes one provider ID on the collection without downloading anything (for example the TheTVDB list it stands for). Other IDs,
    /// the marker and every other field stay as they are.
    /// </summary>
    /// <param name="collectionId">Collection.</param>
    /// <param name="key">Provider key.</param>
    /// <param name="value">The ID, or null to remove it.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    Task SetProviderIdAsync(Guid collectionId, string key, string? value, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The local image file of a library item (a member), or null if it has none on this server.</summary>
    /// <param name="itemId">Item.</param>
    /// <param name="slot">Poster or backdrop.</param>
    /// <returns>The file, or null.</returns>
    ArtworkFile? ItemImage(Guid itemId, ArtworkSlot slot) => null;

    /// <summary>
    /// Gives the collection a copy of the image as its own poster or backdrop, so every client (home rows, the Collections library, apps) shows it. An image the
    /// plugin did not put there (a TMDB match's, or one the administrator set in Jellyfin) is never replaced. With null, the plugin's copy is removed.
    /// </summary>
    /// <param name="collectionId">Collection.</param>
    /// <param name="slot">Poster or backdrop.</param>
    /// <param name="file">The image, or null.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Whether the collection changed.</returns>
    Task<bool> SetArtworkAsync(Guid collectionId, ArtworkSlot slot, ArtworkFile? file, CancellationToken cancellationToken) => Task.FromResult(false);
}
