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
using Microsoft.Extensions.Hosting;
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
            provider.GetRequiredService<ILogger<Reconciler>>(),
            (id, token) => provider.GetRequiredService<CollectionMetadataService>().SyncArtworkAsync(id, token)));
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
            return store;
        });
        serviceCollection.AddHostedService<PreferenceMaintenance>();
        serviceCollection.AddSingleton<Hiding.HiddenMembers>();
        serviceCollection.AddSingleton<Hiding.LibraryEntries>();
        serviceCollection.AddHostedService<Web.WebIntegration>();
        serviceCollection.AddHostedService<LibraryEventListener>();
        serviceCollection.AddSingleton<ILibraryGateway, JellyfinLibraryGateway>();
        serviceCollection.AddSingleton<IUserLibrary, JellyfinUserLibrary>();
        serviceCollection.AddSingleton<ICollectionGateway, JellyfinCollectionGateway>();
        serviceCollection.AddSingleton<ICollectionMetadata, JellyfinCollectionMetadata>();
        serviceCollection.AddSingleton<CollectionMetadataService>();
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
        serviceCollection.AddSingleton<Views.DateDiagnostics>();
        serviceCollection.AddSingleton<AdminDescriber>();
        serviceCollection.AddSingleton<CollectionProjector>();
        serviceCollection.AddSingleton<TemplateService>();
        serviceCollection.AddSingleton(provider => new CommunityTemplates(provider.GetRequiredService<IHttpClientFactory>()));
    }
}

/// <summary>
/// At server start, sets aside (never deletes) the viewing-preference files of users that no longer exist. This is a hosted service, not part of the store's creation, because the store is
/// created lazily, on the first request that needs it. If the user list cannot be read, or is empty, nothing is touched.
/// </summary>
public sealed class PreferenceMaintenance : IHostedService
{
    private readonly UserPreferenceStore _store;
    private readonly IUserManager _users;
    private readonly ILogger<PreferenceMaintenance> _logger;

    /// <summary>Initializes a new instance of the <see cref="PreferenceMaintenance"/> class.</summary>
    /// <param name="store">The preference store.</param>
    /// <param name="users">Jellyfin's user manager.</param>
    /// <param name="logger">Logger.</param>
    public PreferenceMaintenance(UserPreferenceStore store, IUserManager users, ILogger<PreferenceMaintenance> logger)
    {
        _store = store;
        _users = users;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _store.QuarantineUnknownUsers(_users.GetUsers().Select(u => u.Id).ToList(), DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NullReferenceException or ObjectDisposedException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Viewing preferences of removed users were not set aside; they are left as they are.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
