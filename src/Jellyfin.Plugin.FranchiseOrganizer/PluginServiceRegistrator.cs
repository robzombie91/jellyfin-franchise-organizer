using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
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
        static string Root(IServiceProvider provider)
            => Path.Combine(provider.GetRequiredService<IApplicationPaths>().PluginConfigurationsPath, "FranchiseOrganizer");

        serviceCollection.AddSingleton(provider => new FranchiseStore(Root(provider), provider.GetRequiredService<ILogger<FranchiseStore>>()));
        serviceCollection.AddSingleton(provider => new ProjectionSwitch(Root(provider)));
        serviceCollection.AddSingleton(provider => new Reconciler(
            provider.GetRequiredService<FranchiseStore>(),
            provider.GetRequiredService<CollectionProjector>(),
            Root(provider),
            provider.GetRequiredService<ILogger<Reconciler>>()));
        serviceCollection.AddSingleton(provider =>
        {
            var libraryManager = provider.GetRequiredService<ILibraryManager>();
            return new ReconcileScheduler(
                provider.GetRequiredService<Reconciler>(),
                provider.GetRequiredService<CollectionProjector>(),
                () => libraryManager.IsScanRunning,
                () => TimeSpan.FromSeconds(Math.Clamp(Plugin.Instance?.Configuration.ReconcileDelaySeconds ?? 30, 1, 3600)),
                provider.GetRequiredService<ILogger<ReconcileScheduler>>());
        });
        serviceCollection.AddSingleton<BackupService>();
        serviceCollection.AddSingleton(provider => new FranchiseSettings(Root(provider), provider.GetRequiredService<ILogger<FranchiseSettings>>()));
        serviceCollection.AddSingleton(provider =>
        {
            var store = new UserPreferenceStore(Root(provider), provider.GetRequiredService<ILogger<UserPreferenceStore>>());
            try
            {
                // Preferences of users that no longer exist are set aside (not deleted). If the user list cannot be read, or is empty, nothing is touched.
                var users = provider.GetRequiredService<MediaBrowser.Controller.Library.IUserManager>();
                store.QuarantineUnknownUsers(users.GetUsers().Select(u => u.Id).ToList(), DateTime.UtcNow);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or NullReferenceException or ObjectDisposedException)
            {
                // Leftover files are harmless.
            }

            return store;
        });
        serviceCollection.AddSingleton<Hiding.HiddenMembers>();
        serviceCollection.AddSingleton<Hiding.LibraryEntries>();
        serviceCollection.AddHostedService<Web.WebIntegration>();
        serviceCollection.AddHostedService<LibraryEventListener>();
        serviceCollection.AddSingleton<ILibraryGateway, JellyfinLibraryGateway>();
        serviceCollection.AddSingleton<IUserLibrary, JellyfinUserLibrary>();
        serviceCollection.AddSingleton<ICollectionGateway, JellyfinCollectionGateway>();
        serviceCollection.AddSingleton(provider => new LocationProbe(
            provider.GetRequiredService<ILibraryGateway>(),
            TimeSpan.FromSeconds(5),
            provider.GetRequiredService<ILogger<LocationProbe>>()));
        serviceCollection.AddSingleton<ReferenceResolver>();
        serviceCollection.AddSingleton<FranchiseEditor>();
        serviceCollection.AddSingleton<ViewEditor>();
        serviceCollection.AddSingleton<DraftService>();
        serviceCollection.AddSingleton<Views.DraftDiagnostics>();
        serviceCollection.AddSingleton<Views.ViewBrowser>();
        serviceCollection.AddSingleton<AdminDescriber>();
        serviceCollection.AddSingleton<CollectionProjector>();
    }
}
