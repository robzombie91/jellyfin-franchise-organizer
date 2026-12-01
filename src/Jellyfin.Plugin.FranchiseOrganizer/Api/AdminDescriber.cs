using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Describes a franchise and the state of its references for administrators.</summary>
public sealed class AdminDescriber
{
    private readonly ReferenceResolver _resolver;

    /// <summary>Initializes a new instance of the <see cref="AdminDescriber"/> class.</summary>
    /// <param name="resolver">Resolver.</param>
    public AdminDescriber(ReferenceResolver resolver)
    {
        _resolver = resolver;
    }

    /// <summary>Describes a franchise. Stored titles and paths are left out where the caller cannot see the item.</summary>
    /// <param name="stored">Franchise.</param>
    /// <param name="canSee">Whether the caller may see an item.</param>
    /// <returns>The description.</returns>
    public AdminFranchise Describe(StoredFranchise stored, Func<Guid, bool> canSee)
    {
        var document = stored.Document;
        var sources = document.Sources.Select(s =>
        {
            var resolution = _resolver.Resolve(s.Ref);
            var hidden = resolution.Item is { } found && !canSee(found.Id);
            var candidates = resolution.Candidates.Where(c => canSee(c.Id))
                .Select(c => new CandidateInfo(c.Id, c.Name, c.Path, c.ProviderIds))
                .ToList();

            // A stored title or path may describe a candidate the caller cannot see.
            hidden |= resolution.Candidates.Count > candidates.Count;
            return new AdminSource(s.Id, resolution.Status, hidden ? null : resolution.Item?.Id, hidden ? null : s.Ref, candidates);
        }).ToList();

        return new AdminFranchise(document.Id, document.Name, document.Revision, stored.ETag, document.CollectionId, sources, document.Views);
    }
}
