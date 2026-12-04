using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.FranchiseOrganizer.Configuration;

/// <summary>Plugin settings. Franchise data is stored separately as JSON (D-008).</summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the quiet period, in seconds, before reconciling after library changes or collection
    /// writes. Limited to 1-3600.
    /// </summary>
    public int ReconcileDelaySeconds { get; set; } = 30;
}
