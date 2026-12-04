namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Result of the health check.</summary>
/// <param name="Status">"ok" when the plugin is loaded and serving requests.</param>
/// <param name="Version">Plugin assembly version.</param>
/// <param name="SettingsProblem">Set when the presentation settings file cannot be read (cards and hiding fall back to defaults; writes are refused).</param>
public record HealthResponse(string Status, string Version, string? SettingsProblem = null);
