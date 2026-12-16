using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;

namespace Jellyfin.Plugin.FranchiseOrganizer.Resolution;

/// <summary>Outcome of resolving a reference.</summary>
public enum ResolutionStatus
{
    /// <summary>Exactly one verified item.</summary>
    Resolved,

    /// <summary>Candidates exist but none may be chosen automatically (D-011).</summary>
    Ambiguous,

    /// <summary>No verifiable item.</summary>
    Missing,

    /// <summary>
    /// One item shares the identity but is somewhere else. It may be the renamed original or another copy,
    /// so it is used only after explicit approval (D-028).
    /// </summary>
    ReplacementCandidate
}

/// <summary>Result of resolving a reference.</summary>
/// <param name="Status">Status.</param>
/// <param name="Item">The item when resolved.</param>
/// <param name="Candidates">Candidates when ambiguous or awaiting approval.</param>
public sealed record ResolveResult(ResolutionStatus Status, MediaItem? Item, IReadOnlyList<MediaItem> Candidates);

/// <summary>
/// Turns a durable reference into a current item: cached ID, then provider IDs, then path. Automatic
/// resolution never moves a reference to a different path.
/// </summary>
public sealed class ReferenceResolver
{
    private static readonly ResolveResult Missing = new(ResolutionStatus.Missing, null, []);
    private readonly ILibraryGateway _library;

    /// <summary>Initializes a new instance of the <see cref="ReferenceResolver"/> class.</summary>
    /// <param name="library">Library lookups.</param>
    public ReferenceResolver(ILibraryGateway library)
    {
        _library = library;
    }

    /// <summary>Resolves a reference. Never writes anything.</summary>
    /// <param name="reference">Reference.</param>
    /// <returns>Resolution.</returns>
    public ResolveResult Resolve(MediaRef reference)
    {
        // The cached ID is a hint: both the identity and the location must be verified (D-010, D-028).
        if (_library.GetById(reference.LastItemId) is { } cached && Verifies(reference, cached) && IsAtStoredPath(reference, cached))
        {
            return Found(cached);
        }

        if (reference.ProviderIds.Count > 0)
        {
            var matches = _library.FindByProviderIds(reference.Kind, reference.ProviderIds)
                .Where(i => i.Kind == reference.Kind)
                .DistinctBy(i => i.Id)
                .ToList();

            if (matches.Count > 0)
            {
                // Shared provider IDs identify the work, not the copy. Only the original location shows
                // continuity: a new ID at the same path is the same media, whatever copies exist elsewhere.
                var atStoredPath = matches.Where(i => IsAtStoredPath(reference, i)).ToList();
                if (atStoredPath.Count == 1 && Verifies(reference, atStoredPath[0]))
                {
                    return Found(atStoredPath[0]);
                }

                // Several candidates, one whose other IDs disagree, or a contested original location: never pick.
                if (atStoredPath.Count > 0 || matches.Count != 1 || !Verifies(reference, matches[0]))
                {
                    return new ResolveResult(ResolutionStatus.Ambiguous, null, matches);
                }

                // A reference that was never matched (a template title kept as missing, D-053) has no earlier item it could be
                // confused with: its one verified match is the title, not a replacement of something else.
                if (IsNeverMatched(reference))
                {
                    return Found(matches[0]);
                }

                return new ResolveResult(ResolutionStatus.ReplacementCandidate, null, matches);
            }
        }

        if (!string.IsNullOrEmpty(reference.Path))
        {
            var atPath = _library.FindByPath(reference.Kind, reference.Path).Where(i => Verifies(reference, i)).DistinctBy(i => i.Id).ToList();
            if (atPath.Count > 0)
            {
                return atPath.Count == 1 ? Found(atPath[0]) : new ResolveResult(ResolutionStatus.Ambiguous, null, atPath);
            }
        }

        return Missing;
    }

    private static ResolveResult Found(MediaItem item) => new(ResolutionStatus.Resolved, item, []);

    /// <summary>Whether a reference has never been matched to an item: no item ID and no path, only provider IDs (D-053).</summary>
    /// <param name="reference">Reference.</param>
    /// <returns>True if never matched.</returns>
    public static bool IsNeverMatched(MediaRef reference) => reference.LastItemId == Guid.Empty && string.IsNullOrEmpty(reference.Path);

    private static bool IsAtStoredPath(MediaRef reference, MediaItem item)
        => !string.IsNullOrEmpty(reference.Path) && string.Equals(reference.Path, item.Path, StringComparison.Ordinal);

    // With provider IDs: at least one in common and none in disagreement. Without any: the exact path.
    private static bool Verifies(MediaRef reference, MediaItem item)
    {
        if (item.Kind != reference.Kind)
        {
            return false;
        }

        if (reference.ProviderIds.Count == 0)
        {
            return IsAtStoredPath(reference, item);
        }

        var common = 0;
        foreach (var (provider, value) in reference.ProviderIds)
        {
            var other = item.ProviderIds.FirstOrDefault(p => string.Equals(p.Key, provider, StringComparison.OrdinalIgnoreCase)).Value;
            if (string.IsNullOrWhiteSpace(other))
            {
                continue;
            }

            if (!string.Equals(other.Trim(), value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            common++;
        }

        return common > 0;
    }
}
