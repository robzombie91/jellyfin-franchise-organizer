namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Result of the health check.</summary>
/// <param name="Status">"ok" when the plugin is loaded and serving requests.</param>
/// <param name="Version">Plugin assembly version.</param>
public record HealthResponse(string Status, string Version);
