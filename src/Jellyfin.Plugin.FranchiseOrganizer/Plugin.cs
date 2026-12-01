using Jellyfin.Plugin.FranchiseOrganizer.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.FranchiseOrganizer;

/// <summary>Franchise Organizer plugin entry point.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>Initializes a new instance of the <see cref="Plugin"/> class.</summary>
    /// <param name="applicationPaths">Server paths.</param>
    /// <param name="xmlSerializer">Configuration serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>Gets the loaded plugin.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "Franchise Organizer";

    /// <inheritdoc />
    public override Guid Id => new("c0f4c2a7-5d0e-4a53-9a63-1f6b7a9d2e48");

    /// <inheritdoc />
    public override string Description => "Presents existing media as unified franchises without modifying it.";

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = "FranchiseOrganizer",
            DisplayName = "Franchise Organizer",
            EnableInMainMenu = true,
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.adminPage.html"
        }
    ];
}
