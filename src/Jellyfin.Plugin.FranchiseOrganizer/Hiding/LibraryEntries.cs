using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Hiding;

/// <summary>A franchise card the web client may insert into a library listing.</summary>
/// <param name="FranchiseId">Franchise.</param>
/// <param name="Name">Name.</param>
/// <param name="CollectionId">The native collection, if projected and visible to the user.</param>
/// <param name="LibraryIds">Libraries whose listings show the card: the user's accessible display libraries, or (automatic placement) every library holding a member the user can see.</param>
/// <param name="ImageItemId">Item whose primary image the card shows: the collection if it has one, else the first visible member.</param>
/// <param name="HideOriginals">Whether the members' own cards are replaced by this one, in every library listing (the server only sets it when the user can open a library showing the card and the collection).</param>
/// <param name="MemberIds">The user's visible members; only filled when <paramref name="HideOriginals"/> is on.</param>
/// <param name="SortName">The administrator's sort name for the card, or null to sort by <paramref name="Name"/>.</param>
/// <param name="CustomPoster">Version of the administrator's uploaded poster when it is in use and present (the card then shows <c>Artwork/{id}/Poster?v=</c>; <paramref name="ImageItemId"/> stays the fallback), else null.</param>
/// <param name="Members">The user's visible top-level members (series and films), always filled (Phase 9.4.3). The web client asks Jellyfin, as the user, for these items with the
/// listing's own filters and sort fields, to decide whether the card matches the filters and where it sorts. Only items this user can already see; never used for hiding.</param>
public sealed record LibraryEntry(Guid FranchiseId, string Name, Guid? CollectionId, IReadOnlyList<Guid> LibraryIds, Guid ImageItemId, bool HideOriginals, IReadOnlyList<Guid> MemberIds, string? SortName = null, string? CustomPoster = null, IReadOnlyList<Guid>? Members = null);

/// <summary>What the franchise page shows besides its sections.</summary>
/// <param name="Description">The administrator's own description, or null.</param>
/// <param name="PosterItemId">Item whose primary image is the poster: the collection if it has one, else the first member that has one, else null (placeholder).</param>
/// <param name="BackdropItemId">The same for the backdrop.</param>
/// <param name="MemberIds">The members the user can see, in source order (the page takes the first available description from them).</param>
/// <param name="CustomPoster">Version of the uploaded poster when present (it then takes precedence over <paramref name="PosterItemId"/>, which stays the fallback), else null.</param>
/// <param name="CustomBackdrop">The same for the backdrop.</param>
public sealed record FranchisePageInfo(string? Description, Guid? PosterItemId, Guid? BackdropItemId, IReadOnlyList<Guid> MemberIds, string? CustomPoster = null, string? CustomBackdrop = null);

/// <summary>The franchise cards for a user.</summary>
/// <param name="Revision">Changes whenever the answer might.</param>
/// <param name="Franchises">Entries in name order.</param>
public sealed record LibraryEntriesResult(string Revision, IReadOnlyList<LibraryEntry> Franchises);

/// <summary>
/// Which franchises appear in which libraries for a user (Phase 6.1). Data for the web client only: nothing here is an item,
/// a permission or a server-side filter. A franchise is listed only if it is shown in libraries (default), is readable and
/// has a member the user can see; hiding the originals needs the card, so "Show in library" off also means nothing is hidden
/// (fail open). Any failure yields an empty list.
/// </summary>
public sealed class LibraryEntries
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);
    private readonly FranchiseStore _store;
    private readonly FranchiseSettings _settings;
    private readonly ReferenceResolver _resolver;
    private readonly IUserLibrary _library;
    private readonly ILogger<LibraryEntries> _logger;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (string Key, DateTime At, LibraryEntriesResult Result)> _cache = new();

    /// <summary>Initializes a new instance of the <see cref="LibraryEntries"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="settings">Settings.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="library">User-scoped library.</param>
    /// <param name="logger">Logger.</param>
    public LibraryEntries(FranchiseStore store, FranchiseSettings settings, ReferenceResolver resolver, IUserLibrary library, ILogger<LibraryEntries> logger)
    {
        _store = store;
        _settings = settings;
        _resolver = resolver;
        _library = library;
        _logger = logger;
    }

    /// <summary>Computes (or reuses) the answer for a user.</summary>
    /// <param name="user">User.</param>
    /// <returns>The result.</returns>
    public async Task<LibraryEntriesResult> ForUserAsync(Guid user)
    {
        var key = $"{_store.Generation}.{_settings.Generation}.{_library.ItemsVersion}.{_library.IndexRevision(user)}";
        if (_cache.TryGetValue(user, out var hit) && hit.Key == key && DateTime.UtcNow - hit.At < Lifetime) { return hit.Result; }

        try
        {
            var result = new LibraryEntriesResult(key, await Compute(user).ConfigureAwait(false));
            if (_cache.Count > 256) { _cache.Clear(); }
            _cache[user] = (key, DateTime.UtcNow, result);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not work out library entries; no franchise cards are shown");
            return new LibraryEntriesResult(key, []);
        }
    }

    private async Task<List<LibraryEntry>> Compute(Guid user)
    {
        var off = _settings.NotInLibrary();
        var hiding = _settings.HiddenOriginals();
        var display = _settings.DisplayLibraries();
        var current = _library.AllLibraries();
        var found = new List<LibraryEntry>();
        foreach (var stored in await _store.ListAsync().ConfigureAwait(false))
        {
            var doc = stored.Document;
            if (off.Contains(doc.Id)) { continue; }
            var members = HiddenMembers.VisibleMembers(doc, _resolver, _library, user);
            if (members.Count == 0) { continue; }

            var libraries = members.SelectMany(m => _library.LibrariesOf(user, m)).Distinct().ToList();
            if (libraries.Count == 0) { continue; }

            // Explicit placement: the card goes only to the chosen libraries this user can open (a renamed library is followed by its media paths). Deleted libraries are ignored; if every
            // chosen library is gone the franchise falls back to automatic placement (every library holding a member). A user who can open
            // none of the chosen libraries gets no card and, because nothing replaces the originals for them, no hiding either.
            if (display.TryGetValue(doc.Id, out var chosen) && DisplayLibrary.ResolveAll(chosen, current, out _) is { Count: > 0 } live)
            {
                libraries = live.Where(l => _library.CanAccessLibrary(user, l)).ToList();
                if (libraries.Count == 0) { continue; }
            }

            Guid? collection = doc.CollectionId is { } c && _library.CanSee(user, c) ? c : null;
            var art = _settings.ArtworkOf(doc.Id);
            var image = ChosenItem(doc, art.PosterSourceId, _resolver, members, _library.HasPrimaryImage) is { } chosenPoster ? chosenPoster
                : collection is { } box && _library.HasPrimaryImage(box) ? box : members.FirstOrDefault(_library.HasPrimaryImage, members[0]);
            var hide = hiding.Contains(doc.Id) && collection is not null;
            found.Add(new LibraryEntry(doc.Id, doc.Name, collection, libraries, image, hide, hide ? members : [], _settings.SortNameOf(doc.Id), CustomVersion(doc.Id, art.PosterCustom), members));
        }

        return found.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.FranchiseId).ToList();
    }

    /// <summary>Artwork sources and description for the franchise page, as the user. Null if the franchise cannot be shown to them.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>The information, or null.</returns>
    public async Task<FranchisePageInfo?> PageInfoAsync(Guid user, Guid franchiseId)
    {
        var doc = (await _store.ListAsync().ConfigureAwait(false)).FirstOrDefault(f => f.Document.Id == franchiseId)?.Document;
        if (doc is null) { return null; }
        var members = HiddenMembers.VisibleMembers(doc, _resolver, _library, user);
        if (members.Count == 0) { return null; }

        Guid? collection = doc.CollectionId is { } c && _library.CanSee(user, c) ? c : null;
        var art = _settings.ArtworkOf(franchiseId);
        Guid? poster = ChosenItem(doc, art.PosterSourceId, _resolver, members, _library.HasPrimaryImage) is { } chosenPoster ? chosenPoster : collection is { } a && _library.HasPrimaryImage(a) ? a : members.Where(_library.HasPrimaryImage).Select(m => (Guid?)m).FirstOrDefault();
        Guid? backdrop = ChosenItem(doc, art.BackdropSourceId, _resolver, members, _library.HasBackdrop) is { } chosenBackdrop ? chosenBackdrop : collection is { } b && _library.HasBackdrop(b) ? b : members.Where(_library.HasBackdrop).Select(m => (Guid?)m).FirstOrDefault();
        var description = _settings.DescriptionOf(franchiseId) is { Length: > 0 } own ? own : collection is { } d ? _library.OverviewOf(d) : null; // the collection's own (matched) description when the franchise has none
        return new FranchisePageInfo(description, poster, backdrop, members, CustomVersion(franchiseId, art.PosterCustom), CustomVersion(franchiseId, art.BackdropCustom));
    }

    // The uploaded image's cache-busting version, only if its file is there; otherwise null so the automatic or member artwork is used.
    private string? CustomVersion(Guid franchiseId, CustomImage? image) => _settings.Images.Exists(franchiseId, image) ? image!.Version : null;

    // The item an administrator's chosen source resolves to RIGHT NOW, for this user: the source must belong to the franchise, be a series or movie that
    // resolves unambiguously, be one of the members this user can see, and have the image. Anything else (renamed away, removed, hidden from this user) is
    // null, so the caller falls back to automatic artwork. A source reference never exposes an item the user cannot see.
    internal static Guid? ChosenItem(FranchiseDocument doc, Guid? sourceId, ReferenceResolver resolver, IReadOnlyCollection<Guid> visibleMembers, Func<Guid, bool> hasImage)
    {
        if (sourceId is not { } id || doc.Sources.FirstOrDefault(s => s.Id == id && s.Ref.Kind != MediaKind.Episode) is not { } source) { return null; }
        return resolver.Resolve(source.Ref) is { Status: ResolutionStatus.Resolved, Item: { } item } && visibleMembers.Contains(item.Id) && hasImage(item.Id) ? item.Id : null;
    }
}
