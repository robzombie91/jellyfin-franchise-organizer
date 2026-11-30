using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;

/// <summary>
/// Registers the ownership marker as a known ID of BoxSets, so Jellyfin reads it back from collection.xml.
/// Discovered by the server through reflection.
/// </summary>
public class FranchiseExternalId : IExternalId
{
    /// <summary>Provider-ID key holding the franchise ID.</summary>
    public const string ProviderKey = "FranchiseOrganizer";

    /// <inheritdoc />
    public string ProviderName => "Franchise Organizer";

    /// <inheritdoc />
    public string Key => ProviderKey;

    /// <inheritdoc />
    public ExternalIdMediaType? Type => null;

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is BoxSet;
}
