using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Hiding;

/// <summary>A franchise that stands in for its members in a user's library listings.</summary>
/// <param name="FranchiseId">Franchise.</param>
/// <param name="Name">Name.</param>
/// <param name="CollectionId">The franchise's collection, which the client shows instead of the members.</param>
/// <param name="MemberIds">The user's visible members: series and movies the franchise lists.</param>
public sealed record Replacement(Guid FranchiseId, string Name, Guid CollectionId, IReadOnlyList<Guid> MemberIds);

/// <summary>What a user's listings should hide, and what shows instead.</summary>
/// <param name="Revision">Changes whenever the answer might.</param>
/// <param name="Franchises">Franchises with hiding on and a replacement the user can open, in name order.</param>
public sealed record HiddenMembersResult(string Revision, IReadOnlyList<Replacement> Franchises);

/// <summary>
/// Resolves, per user, which original items a franchise replaces in library listings. This is only data for the web
/// client: nothing here changes a permission, an item or a listing the server sends. A franchise appears only if it can
/// be shown (fail open): hiding on, readable document, a collection and a source the user can see.
/// </summary>
public sealed class HiddenMembers
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);
    private readonly FranchiseStore _store;
    private readonly FranchiseSettings _settings;
    private readonly ReferenceResolver _resolver;
    private readonly IUserLibrary _library;
    private readonly ILogger<HiddenMembers> _logger;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (string Key, DateTime At, HiddenMembersResult Result)> _cache = new();

    /// <summary>Initializes a new instance of the <see cref="HiddenMembers"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="settings">Settings.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="library">User-scoped library.</param>
    /// <param name="logger">Logger.</param>
    public HiddenMembers(FranchiseStore store, FranchiseSettings settings, ReferenceResolver resolver, IUserLibrary library, ILogger<HiddenMembers> logger)
    {
        _store = store;
        _settings = settings;
        _resolver = resolver;
        _library = library;
        _logger = logger;
    }

    /// <summary>Computes (or reuses) the answer for a user. Any failure yields "hide nothing".</summary>
    /// <param name="user">User.</param>
    /// <returns>The result.</returns>
    public async Task<HiddenMembersResult> ForUserAsync(Guid user)
    {
        // Keyed on everything it depends on: franchises, settings, library items, and this user's access.
        var key = $"{_store.Generation}.{_settings.Generation}.{_library.ItemsVersion}.{_library.IndexRevision(user)}";
        if (_cache.TryGetValue(user, out var hit) && hit.Key == key && DateTime.UtcNow - hit.At < Lifetime) { return hit.Result; }

        try
        {
            var result = new HiddenMembersResult(key, await Compute(user).ConfigureAwait(false));
            if (_cache.Count > 256) { _cache.Clear(); }
            _cache[user] = (key, DateTime.UtcNow, result);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not work out hidden members; nothing is hidden");
            return new HiddenMembersResult(key, []);
        }
    }

    private async Task<List<Replacement>> Compute(Guid user)
    {
        var enabled = _settings.HiddenOriginals();
        var found = new List<Replacement>();
        if (enabled.Count == 0) { return found; }

        foreach (var stored in await _store.ListAsync().ConfigureAwait(false))
        {
            var doc = stored.Document;
            if (!enabled.Contains(doc.Id) || doc.CollectionId is not { } collection || !_library.CanSee(user, collection)) { continue; }

            var members = VisibleMembers(doc, _resolver, _library, user);
            if (members.Count > 0) { found.Add(new Replacement(doc.Id, doc.Name, collection, members)); }
        }

        return found.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.FranchiseId).ToList();
    }

    /// <summary>The series and movies a franchise lists that the user can see. A series used only as an anchor target is not a member (D-034).</summary>
    /// <param name="doc">Franchise.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="library">User library.</param>
    /// <param name="user">User.</param>
    /// <returns>Item IDs, distinct, in source order.</returns>
    internal static List<Guid> VisibleMembers(FranchiseDocument doc, ReferenceResolver resolver, IUserLibrary library, Guid user)
    {
        var listed = doc.Views.SelectMany(v => v.All()).Select(ViewNodes.SourceOf).OfType<Guid>().ToHashSet();
        var members = new List<Guid>();
        foreach (var source in doc.Sources.Where(s => s.Ref.Kind != MediaKind.Episode && listed.Contains(s.Id)))
        {
            if (resolver.Resolve(source.Ref).Item is { } item && library.CanSee(user, item.Id)) { members.Add(item.Id); }
        }

        return members.Distinct().ToList();
    }
}
