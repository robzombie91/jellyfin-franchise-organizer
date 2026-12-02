using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Web;

/// <summary>The payload File Transformation hands to a callback.</summary>
public class PatchPayload
{
    /// <summary>Gets or sets the file content.</summary>
    public string? Contents { get; set; }
}

/// <summary>Adds the franchise browser's script to the web client's page, in memory (D-005, D-015).</summary>
public static class IndexTransform
{
    private const string Tag = "<script type=\"module\" src=\"../FranchiseOrganizer/Client/main.js\"></script>";

    /// <summary>The callback. It never fails and never returns an empty page: on any doubt the page is unchanged (W8).</summary>
    /// <param name="payload">File Transformation payload.</param>
    /// <returns>The page.</returns>
    public static string? Transform(PatchPayload payload)
    {
        var html = payload?.Contents;
        try
        {
            if (string.IsNullOrEmpty(html) || html.Contains(Tag, StringComparison.Ordinal) || !html.Contains("</body>", StringComparison.Ordinal)) { return html; }
            return html.Replace("</body>", Tag + "</body>", StringComparison.Ordinal);
        }
        catch
        {
            return html;
        }
    }
}

/// <summary>Registers the callback with the File Transformation plugin, if it is installed. Without it the web client is stock.</summary>
public sealed class WebIntegration : IHostedService
{
    private readonly ILogger<WebIntegration> _logger;

    /// <summary>Initializes a new instance of the <see cref="WebIntegration"/> class.</summary>
    /// <param name="logger">Logger.</param>
    public WebIntegration(ILogger<WebIntegration> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var register = AssemblyLoadContext.All.SelectMany(c => c.Assemblies)
                .FirstOrDefault(a => a.GetName().Name == "Jellyfin.Plugin.FileTransformation")
                ?.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface")
                ?.GetMethod("RegisterTransformation");
            if (register is null)
            {
                _logger.LogInformation("File Transformation is not installed: the franchise browser is available from its own page only");
                return Task.CompletedTask;
            }

            var json = JsonSerializer.Serialize(new
            {
                id = new Guid("5d0b7a52-3c4e-4c8b-9f61-8e2a1d6b4c30"),
                fileNamePattern = "index.html",
                callbackAssembly = typeof(IndexTransform).Assembly.FullName,
                callbackClass = typeof(IndexTransform).FullName,
                callbackMethod = nameof(IndexTransform.Transform)
            });

            // The payload must be File Transformation's own JObject type (W9).
            var payload = register.GetParameters()[0].ParameterType
                .GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, [typeof(string)])!
                .Invoke(null, [json]);
            register.Invoke(null, [payload]);
            _logger.LogInformation("Franchise browser registered with File Transformation");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Registration with File Transformation failed; the web client stays stock");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
