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
}
