using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Hiding;

/// <summary>A franchise card the web client may insert into a library listing.</summary>
/// <param name="FranchiseId">Franchise.</param>
/// <param name="Name">Name.</param>
/// <param name="CollectionId">The native collection, if projected and visible to the user.</param>
/// <param name="LibraryIds">Libraries holding at least one member the user can see.</param>
/// <param name="ImageItemId">Item whose primary image the card shows: the collection if it has one, else the first visible member.</param>
/// <param name="HideOriginals">Whether the members' own cards are replaced by this one.</param>
/// <param name="MemberIds">The user's visible members; only filled when <paramref name="HideOriginals"/> is on.</param>
public sealed record LibraryEntry(Guid FranchiseId, string Name, Guid? CollectionId, IReadOnlyList<Guid> LibraryIds, Guid ImageItemId, bool HideOriginals, IReadOnlyList<Guid> MemberIds);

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
        var found = new List<LibraryEntry>();
        foreach (var stored in await _store.ListAsync().ConfigureAwait(false))
        {
            var doc = stored.Document;
            if (off.Contains(doc.Id)) { continue; }
            var members = HiddenMembers.VisibleMembers(doc, _resolver, _library, user);
            if (members.Count == 0) { continue; }

            var libraries = members.SelectMany(m => _library.LibrariesOf(user, m)).Distinct().ToList();
            if (libraries.Count == 0) { continue; }

            Guid? collection = doc.CollectionId is { } c && _library.CanSee(user, c) ? c : null;
            var image = collection is { } box && _library.HasPrimaryImage(box) ? box : members[0];
            var hide = hiding.Contains(doc.Id) && collection is not null;
            found.Add(new LibraryEntry(doc.Id, doc.Name, collection, libraries, image, hide, hide ? members : []));
        }

        return found.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.FranchiseId).ToList();
    }
}
