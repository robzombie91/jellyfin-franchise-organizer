using Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer;

/// <summary>Registers the plugin's services.</summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton(provider => new FranchiseStore(
            Path.Combine(provider.GetRequiredService<IApplicationPaths>().PluginConfigurationsPath, "FranchiseOrganizer"),
            provider.GetRequiredService<ILogger<FranchiseStore>>()));
        serviceCollection.AddSingleton<ILibraryGateway, JellyfinLibraryGateway>();
        serviceCollection.AddSingleton<IUserLibrary, JellyfinUserLibrary>();
        serviceCollection.AddSingleton<ICollectionGateway, JellyfinCollectionGateway>();
        serviceCollection.AddSingleton<ReferenceResolver>();
        serviceCollection.AddSingleton<FranchiseEditor>();
        serviceCollection.AddSingleton<CollectionProjector>();
    }
}
