// Test-only plugin: registers a no-op <script> with File Transformation by reflection (D-005).
// FO_PROBE_MODE selects the callback behaviour: inject | throw | null | empty.
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FtProbe;

public class Plugin(IApplicationPaths paths, IXmlSerializer xml) : BasePlugin<BasePluginConfiguration>(paths, xml)
{
    public override string Name => "FT Probe";

    public override Guid Id => new("7a1d9b0e-2f64-4b8e-8c55-0e9f3a2b6d11");
}

public class Registrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost host)
        => services.AddHostedService<Registration>();
}

public class PatchPayload
{
    public string? Contents { get; set; }
}

public static class Callback
{
    private const string Tag = "<script defer src=\"../FtProbe/client.js\"></script>";

    public static string? Transform(PatchPayload payload)
    {
        switch (Environment.GetEnvironmentVariable("FO_PROBE_MODE"))
        {
            case "throw": throw new InvalidOperationException("FtProbe: deliberate failure");
            case "null": return null;
            case "empty": return string.Empty;
        }

        var html = payload.Contents!;
        return html.Contains(Tag, StringComparison.Ordinal) ? html : html.Replace("</body>", Tag + "</body>", StringComparison.Ordinal);
    }
}

public class Registration(ILogger<Registration> logger) : IHostedService
{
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
                logger.LogWarning("FtProbe: File Transformation not found");
                return Task.CompletedTask;
            }

            var json = JsonSerializer.Serialize(new
            {
                id = new Guid("3c2e8f4a-91b7-4d0c-a6e2-5b4f1d8c7a90"),
                fileNamePattern = "index.html",
                callbackAssembly = typeof(Callback).Assembly.FullName,
                callbackClass = typeof(Callback).FullName,
                callbackMethod = nameof(Callback.Transform),
            });

            // Build the JObject with File Transformation's own Newtonsoft type.
            var payload = register.GetParameters()[0].ParameterType
                .GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, [typeof(string)])!
                .Invoke(null, [json]);
            register.Invoke(null, [payload]);
            logger.LogInformation("FtProbe: registered");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "FtProbe: registration failed");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

[ApiController]
[Route("FtProbe")]
public class ProbeController : ControllerBase
{
    // Anonymous because a <script> tag cannot authenticate. Static text, no server data.
    [AllowAnonymous]
    [HttpGet("client.js")]
    public ContentResult Script() => Content(
        "document.documentElement.dataset.ftProbe = 'loaded'; console.info('FtProbe loaded');",
        "application/javascript");
}
