using System.Text.RegularExpressions;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;

namespace Jellyfin.Plugin.FranchiseOrganizer.Services;

/// <summary>What the administrator sees of the franchise collection's own Jellyfin metadata.</summary>
/// <param name="CollectionId">The franchise's collection, if it has one of its own.</param>
/// <param name="Available">Whether the collection exists and belongs to the franchise, so it can be matched.</param>
/// <param name="Reason">Why it cannot be matched, when it cannot.</param>
/// <param name="SearchName">The name to search for first (the franchise's name).</param>
/// <param name="ProviderIds">The match's provider IDs (for example Tmdb); empty when unmatched.</param>
/// <param name="Overview">The collection's description.</param>
/// <param name="HasPoster">Whether the collection has a poster.</param>
/// <param name="HasBackdrop">Whether the collection has a backdrop.</param>
/// <param name="Locked">Whether Jellyfin's refreshes skip the collection.</param>
public record CollectionMetadataStatus(Guid? CollectionId, bool Available, string? Reason, string SearchName, IReadOnlyDictionary<string, string> ProviderIds, string? Overview, bool HasPoster, bool HasBackdrop, bool Locked);

/// <summary>Matches a franchise's own collection to a metadata provider's collection (TMDB), as Identify does for a hand-made collection.</summary>
public sealed partial class CollectionMetadataService
{
    /// <summary>The longest search text accepted.</summary>
    public const int MaxSearchLength = 200;

    private readonly FranchiseStore _store;
    private readonly ICollectionGateway _collections;
    private readonly ICollectionMetadata _metadata;

    /// <summary>Initializes a new instance of the <see cref="CollectionMetadataService"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="collections">Collections.</param>
    /// <param name="metadata">Jellyfin's metadata for collections.</param>
    public CollectionMetadataService(FranchiseStore store, ICollectionGateway collections, ICollectionMetadata metadata)
    {
        _store = store;
        _collections = collections;
        _metadata = metadata;
    }

    /// <summary>The collection's metadata.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The status.</returns>
    public async Task<CollectionMetadataStatus> StatusAsync(Guid franchiseId)
    {
        var doc = await Document(franchiseId).ConfigureAwait(false);
        var empty = new Dictionary<string, string>();
        if (OwnedCollection(doc, out var reason) is not { } collectionId || _metadata.State(collectionId) is not { } state)
        {
            return new CollectionMetadataStatus(doc.CollectionId, false, reason ?? "The franchise's collection no longer exists. Sync the franchise to create it again.", doc.Name, empty, null, false, false, true);
        }

        return new CollectionMetadataStatus(collectionId, true, null, doc.Name, state.ProviderIds, state.Overview, state.HasPoster, state.HasBackdrop, state.Locked);
    }

    /// <summary>Searches the metadata providers for collections.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="name">Name to search for.</param>
    /// <param name="year">Optional year.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The results.</returns>
    public async Task<IReadOnlyList<CollectionMatch>> SearchAsync(Guid franchiseId, string? name, int? year, CancellationToken cancellationToken)
    {
        var text = name?.Trim();
        if (string.IsNullOrEmpty(text)) { throw new FranchiseException(FranchiseError.Invalid, "Enter a name to search for."); }
        if (text.Length > MaxSearchLength || text.Any(char.IsControl)) { throw new FranchiseException(FranchiseError.Invalid, $"The search must be at most {MaxSearchLength} characters, without control characters."); }
        if (year is < 1800 or > 2200) { throw new FranchiseException(FranchiseError.Invalid, "The year must be between 1800 and 2200."); }
        var collectionId = await Owned(franchiseId).ConfigureAwait(false);
        try
        {
            return await _metadata.SearchAsync(collectionId, text, year, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new FranchiseException(FranchiseError.Unavailable, $"The metadata provider could not be reached: {ex.Message}");
        }
    }

    /// <summary>Matches the collection to a search result and downloads its metadata and images.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="match">The chosen result, as the search returned it.</param>
    /// <param name="replaceImages">Whether to replace images the collection already has.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The status afterwards.</returns>
    public async Task<CollectionMetadataStatus> ApplyAsync(Guid franchiseId, CollectionMatch? match, bool replaceImages, CancellationToken cancellationToken)
    {
        var clean = Validate(match);
        var collectionId = await Owned(franchiseId).ConfigureAwait(false);
        await Provider(() => _metadata.ApplyAsync(collectionId, clean, replaceImages, cancellationToken)).ConfigureAwait(false);
        return await StatusAsync(franchiseId).ConfigureAwait(false);
    }

    /// <summary>Downloads the matched collection's metadata and images again.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The status afterwards.</returns>
    public async Task<CollectionMetadataStatus> RefreshAsync(Guid franchiseId, CancellationToken cancellationToken)
    {
        var collectionId = await Owned(franchiseId).ConfigureAwait(false);
        await Provider(() => _metadata.RefreshAsync(collectionId, cancellationToken)).ConfigureAwait(false);
        return await StatusAsync(franchiseId).ConfigureAwait(false);
    }

    /// <summary>Removes the match, its description and its images, and locks the collection again.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The status afterwards.</returns>
    public async Task<CollectionMetadataStatus> ForgetAsync(Guid franchiseId, CancellationToken cancellationToken)
    {
        var collectionId = await Owned(franchiseId).ConfigureAwait(false);
        await _metadata.ForgetAsync(collectionId, cancellationToken).ConfigureAwait(false);
        return await StatusAsync(franchiseId).ConfigureAwait(false);
    }

    /// <summary>
    /// The search result as sent back by the client, checked: it only reaches Jellyfin's own Identify, but the marker must never be overwritten
    /// and nothing oversized or malformed is stored on the collection.
    /// </summary>
    /// <param name="match">The result.</param>
    /// <returns>The cleaned result.</returns>
    public static CollectionMatch Validate(CollectionMatch? match)
    {
        if (match is null) { throw new FranchiseException(FranchiseError.Invalid, "Choose a search result."); }
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in match.ProviderIds ?? new Dictionary<string, string>())
        {
            if (string.Equals(key, Jellyfin.FranchiseExternalId.ProviderKey, StringComparison.OrdinalIgnoreCase))
            {
                throw new FranchiseException(FranchiseError.Invalid, "The franchise's own ID cannot be part of a match.");
            }

            if (string.IsNullOrWhiteSpace(value)) { continue; }
            if (!ProviderKey().IsMatch(key ?? string.Empty) || value.Length > 100 || value.Any(char.IsControl))
            {
                throw new FranchiseException(FranchiseError.Invalid, "The match has an invalid provider ID.");
            }

            ids[key!] = value.Trim();
        }

        if (ids.Count == 0) { throw new FranchiseException(FranchiseError.Invalid, "The match has no provider ID."); }
        if (ids.Count > 10) { throw new FranchiseException(FranchiseError.Invalid, "The match has too many provider IDs."); }

        static string? Text(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : value.Length > max ? value[..max] : value;
        var image = Uri.TryCreate(match.ImageUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && match.ImageUrl!.Length <= 2000 ? match.ImageUrl : null;
        var year = match.Year is >= 1800 and <= 2200 ? match.Year : null;
        var provider = match.Provider is { Length: <= 100 } p && !p.Any(char.IsControl) ? p : null;
        return new CollectionMatch(Text(match.Name, 300), year, image, Text(match.Overview, 20000), ids, provider);
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,40}$")]
    private static partial Regex ProviderKey();

    private static async Task Provider(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new FranchiseException(FranchiseError.Unavailable, $"The metadata provider could not be reached: {ex.Message}");
        }
    }

    private async Task<Model.FranchiseDocument> Document(Guid franchiseId)
        => (await _store.GetAsync(franchiseId).ConfigureAwait(false))?.Document ?? throw new FranchiseException(FranchiseError.NotFound, "No such franchise.");

    private async Task<Guid> Owned(Guid franchiseId)
        => OwnedCollection(await Document(franchiseId).ConfigureAwait(false), out var reason) ?? throw new FranchiseException(FranchiseError.Conflict, reason!);

    // Only the franchise's own collection is ever changed: it must exist, carry the franchise's marker and live in the server's collections folder.
    private Guid? OwnedCollection(Model.FranchiseDocument doc, out string? reason)
    {
        reason = null;
        if (doc.CollectionId is not { } id) { reason = "The franchise has no collection yet. Sync the franchise to create it."; return null; }
        if (_collections.Get(id) is not { } state) { reason = "The franchise's collection no longer exists. Sync the franchise to create it again."; return null; }
        if (!string.Equals(state.Marker, CollectionProjector.MarkerFor(doc.Id), StringComparison.Ordinal) || !state.IsManaged)
        {
            reason = "The collection is not the franchise's own, so its metadata is left alone.";
            return null;
        }

        return id;
    }
}
