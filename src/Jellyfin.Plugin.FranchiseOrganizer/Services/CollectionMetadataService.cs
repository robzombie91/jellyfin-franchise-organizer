using System.Text.RegularExpressions;
using Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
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
/// <param name="TvdbList">The TheTVDB list saved on the collection, if any (kept apart from the match's provider IDs).</param>
public record CollectionMetadataStatus(Guid? CollectionId, bool Available, string? Reason, string SearchName, IReadOnlyDictionary<string, string> ProviderIds, string? Overview, bool HasPoster, bool HasBackdrop, bool Locked, string? TvdbList = null);

/// <summary>A TMDB collection that some of the franchise's movies belong to.</summary>
/// <param name="Id">TMDB collection ID.</param>
/// <param name="Name">Its name, as the movies' metadata gives it.</param>
/// <param name="Members">How many of the franchise's movies belong to it.</param>
/// <param name="Movies">How many movies the franchise has.</param>
public record TmdbCollectionSuggestion(string Id, string? Name, int Members, int Movies);

/// <summary>An official TheTVDB list that some of the franchise's members are on.</summary>
/// <param name="Id">List ID.</param>
/// <param name="Members">How many members are on it.</param>
/// <param name="Total">How many members the franchise has (in the library).</param>
/// <param name="Url">Where to see it on TheTVDB.</param>
public record TvdbListSuggestion(string Id, int Members, int Total, string Url);

/// <summary>What the franchise's own members say about the collections they belong to.</summary>
/// <param name="Tmdb">TMDB collections, most members first.</param>
/// <param name="TvdbAvailable">Whether the TheTVDB plugin is installed and running.</param>
/// <param name="TvdbLists">TheTVDB lists, most members first (empty without the plugin).</param>
/// <param name="TvdbList">The list saved on the collection, if any.</param>
public record CollectionSuggestions(IReadOnlyList<TmdbCollectionSuggestion> Tmdb, bool TvdbAvailable, IReadOnlyList<TvdbListSuggestion> TvdbLists, string? TvdbList);

/// <summary>Matches a franchise's own collection to a metadata provider's collection (TMDB), as Identify does for a hand-made collection.</summary>
public sealed partial class CollectionMetadataService
{
    /// <summary>The longest search text accepted.</summary>
    public const int MaxSearchLength = 200;

    private readonly FranchiseStore _store;
    private readonly ICollectionGateway _collections;
    private readonly ICollectionMetadata _metadata;
    private readonly ReferenceResolver? _resolver;
    private readonly FranchiseSettings? _settings;

    /// <summary>Initializes a new instance of the <see cref="CollectionMetadataService"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="collections">Collections.</param>
    /// <param name="metadata">Jellyfin's metadata for collections.</param>
    /// <param name="resolver">Finds the members in the library (for suggestions and artwork).</param>
    /// <param name="settings">The franchises' artwork choices (to give each collection its franchise's artwork).</param>
    public CollectionMetadataService(FranchiseStore store, ICollectionGateway collections, ICollectionMetadata metadata, ReferenceResolver? resolver = null, FranchiseSettings? settings = null)
    {
        _settings = settings;
        _resolver = resolver;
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

        var ids = state.ProviderIds.Where(p => !IsTvdbList(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        var list = state.ProviderIds.FirstOrDefault(p => IsTvdbList(p.Key)).Value;
        return new CollectionMetadataStatus(collectionId, true, null, doc.Name, ids, state.Overview, state.HasPoster, state.HasBackdrop, state.Locked, string.IsNullOrWhiteSpace(list) ? null : list);
    }

    /// <summary>
    /// What the franchise's own members say: the TMDB collections its movies belong to and, with the TheTVDB plugin, the official lists its members are on.
    /// Read from the library only; nothing is downloaded.
    /// </summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The suggestions.</returns>
    public async Task<CollectionSuggestions> SuggestionsAsync(Guid franchiseId)
    {
        var doc = await Document(franchiseId).ConfigureAwait(false);
        var members = _resolver is null ? [] : _metadata.MembersOf(doc.Sources
            .Select(x => _resolver.Resolve(x.Ref))
            .Where(r => r.Status == ResolutionStatus.Resolved && r.Item is not null)
            .Select(r => r.Item!.Id));
        var movies = members.Count(m => m.IsMovie);
        var tmdb = members.Where(m => m.IsMovie && m.TmdbCollectionId is not null)
            .GroupBy(m => m.TmdbCollectionId!, StringComparer.Ordinal)
            .Select(g => new TmdbCollectionSuggestion(g.Key, g.Select(m => m.TmdbCollectionName).OfType<string>().GroupBy(n => n).OrderByDescending(n => n.Count()).Select(n => n.Key).FirstOrDefault(), g.Count(), movies))
            .OrderByDescending(x => x.Members).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var tvdb = _metadata.TvdbAvailable;
        var lists = !tvdb ? [] : members.SelectMany(m => m.TvdbListIds.Distinct().Select(id => (id, m.ItemId)))
            .GroupBy(x => x.id, StringComparer.Ordinal)
            .Select(g => new TvdbListSuggestion(g.Key, g.Count(), members.Count, TvdbListUrl(g.Key)))
            .OrderByDescending(x => x.Members).ThenBy(x => x.Id, StringComparer.Ordinal)
            .Take(20)
            .ToList();
        string? saved = null;
        if (OwnedCollection(doc, out _) is { } box && _metadata.State(box) is { } state)
        {
            saved = state.ProviderIds.FirstOrDefault(p => IsTvdbList(p.Key)).Value;
        }

        return new CollectionSuggestions(tmdb, tvdb, lists, string.IsNullOrWhiteSpace(saved) ? null : saved);
    }

    /// <summary>
    /// Matches the collection to the TMDB collection most of the franchise's movies belong to, when there is a clear one (at least two movies, more than half
    /// of them) and the collection has no match yet. Used for new franchises when the administrator turned it on.
    /// </summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Whether a match was made.</returns>
    public async Task<bool> AutoMatchAsync(Guid franchiseId, CancellationToken cancellationToken)
    {
        var status = await StatusAsync(franchiseId).ConfigureAwait(false);
        if (!status.Available || status.ProviderIds.Count > 0) { return false; }
        var best = (await SuggestionsAsync(franchiseId).ConfigureAwait(false)).Tmdb.FirstOrDefault();
        if (best is null || best.Members < 2 || best.Members * 2 <= best.Movies) { return false; }
        await ApplyAsync(franchiseId, new CollectionMatch(best.Name, null, null, null, new Dictionary<string, string> { ["Tmdb"] = best.Id }, "TheMovieDb"), true, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// For a franchise just created: <see cref="AutoMatchAsync"/> when the new-franchise defaults ask for it. Never fails the creation: a provider that
    /// cannot be reached, a missing collection or a slow answer (over a minute) only means no match is made.
    /// </summary>
    /// <param name="franchiseId">The new franchise.</param>
    /// <param name="settings">Settings (for the defaults).</param>
    /// <returns>Whether a match was made.</returns>
    public async Task<bool> MatchNewFranchiseAsync(Guid franchiseId, FranchiseSettings settings)
    {
        if (!settings.Defaults().MatchCollection) { return false; }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            return await AutoMatchAsync(franchiseId, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FranchiseException or OperationCanceledException or HttpRequestException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Gives the franchise's collection its franchise's poster and backdrop, as copies on the collection itself, so places the plugin's web client does not
    /// touch (home rows, the Collections library, apps) show them too. The image is the uploaded one, else the chosen member's, else the first member's that
    /// has one, as on the franchise page. A collection's own image (a TMDB match's, or one set in Jellyfin) is left alone; nothing changes for an unchanged image.
    /// </summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>How many images changed.</returns>
    public async Task<int> SyncArtworkAsync(Guid franchiseId, CancellationToken cancellationToken)
    {
        if (_settings is null || _settings.Problem is not null) { return 0; }
        if ((await _store.GetAsync(franchiseId).ConfigureAwait(false))?.Document is not { } doc || OwnedCollection(doc, out _) is not { } collectionId) { return 0; }

        var members = Members(doc);
        var art = _settings.ArtworkOf(franchiseId);
        var changed = 0;
        foreach (var (slot, custom, chosen) in new[] { (ArtworkSlot.Poster, art.PosterCustom, art.PosterSourceId), (ArtworkSlot.Backdrop, art.BackdropCustom, art.BackdropSourceId) })
        {
            var file = custom is not null && _settings.Images.Exists(franchiseId, custom) ? new ArtworkFile(_settings.Images.PathOf(franchiseId, custom), "upload|" + custom.Sha256) : null;
            if (file is null && _resolver is not null && Hiding.LibraryEntries.ChosenItem(doc, chosen, _resolver, members, m => _metadata.ItemImage(m, slot) is not null) is { } item)
            {
                file = _metadata.ItemImage(item, slot);
            }

            file ??= members.Select(m => _metadata.ItemImage(m, slot)).FirstOrDefault(f => f is not null);
            if (await _metadata.SetArtworkAsync(collectionId, slot, file, cancellationToken).ConfigureAwait(false)) { changed++; }
        }

        return changed;
    }

    /// <summary><see cref="SyncArtworkAsync"/>, for callers whose own work is done: a failure only costs the collection's artwork until the next sync.</summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>How many images changed (0 on failure).</returns>
    public async Task<int> SyncArtworkQuietlyAsync(Guid franchiseId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await SyncArtworkAsync(franchiseId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FranchiseException or InvalidOperationException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Saves (or, with null, removes) the TheTVDB list the collection stands for, as a provider ID on the collection. Nothing is downloaded from TheTVDB.
    /// </summary>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="listId">The list ID (digits), or null.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The status afterwards.</returns>
    public async Task<CollectionMetadataStatus> SetTvdbListAsync(Guid franchiseId, string? listId, CancellationToken cancellationToken)
    {
        var id = string.IsNullOrWhiteSpace(listId) ? null : listId.Trim();
        if (id is not null)
        {
            if (id.Length > 12 || !id.All(char.IsAsciiDigit)) { throw new FranchiseException(FranchiseError.Invalid, "A TheTVDB list ID is a number."); }
            if (!_metadata.TvdbAvailable) { throw new FranchiseException(FranchiseError.Conflict, "The TheTVDB plugin is not installed or not running."); }
        }

        var collectionId = await Owned(franchiseId).ConfigureAwait(false);
        await _metadata.SetProviderIdAsync(collectionId, JellyfinCollectionMetadata.TvdbListKey, id, cancellationToken).ConfigureAwait(false);
        return await StatusAsync(franchiseId).ConfigureAwait(false);
    }

    /// <summary>Where a TheTVDB list is shown on TheTVDB's site.</summary>
    /// <param name="id">List ID.</param>
    /// <returns>The address.</returns>
    public static string TvdbListUrl(string id) => $"https://www.thetvdb.com/dereferrer/list/{Uri.EscapeDataString(id)}";

    private static bool IsTvdbList(string key) => string.Equals(key, JellyfinCollectionMetadata.TvdbListKey, StringComparison.OrdinalIgnoreCase);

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
        await SyncArtworkQuietlyAsync(franchiseId, cancellationToken).ConfigureAwait(false); // where the match brought no image, the franchise's own goes back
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
        await SyncArtworkQuietlyAsync(franchiseId, cancellationToken).ConfigureAwait(false); // where the match brought no image, the franchise's own goes back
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
        await SyncArtworkQuietlyAsync(franchiseId, cancellationToken).ConfigureAwait(false);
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

            if (string.IsNullOrWhiteSpace(value) || IsTvdbList(key ?? string.Empty)) { continue; } // the TheTVDB list is saved on its own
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

    // The series and movies the franchise lists, for every user: what the franchise page's automatic artwork is taken from (HiddenMembers.VisibleMembers, without a user).
    private List<Guid> Members(Model.FranchiseDocument doc)
    {
        if (_resolver is null) { return []; }
        var listed = doc.Views.SelectMany(v => Model.ViewNodes.All(v)).Select(Model.ViewNodes.SourceOf).OfType<Guid>().ToHashSet();
        return doc.Sources.Where(x => x.Ref.Kind != Model.MediaKind.Episode && listed.Contains(x.Id))
            .Select(x => _resolver.Resolve(x.Ref).Item?.Id).OfType<Guid>().Distinct().ToList();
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
