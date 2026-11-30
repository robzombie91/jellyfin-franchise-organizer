using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>build.yaml, meta.json and the assembly must describe the same plugin.</summary>
public class ManifestTests
{
    private static readonly string BuildYaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "build.yaml"));

    private static readonly JsonElement Meta = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "meta.json"))).RootElement;

    private static string Yaml(string key)
        => Regex.Match(BuildYaml, $"^{key}: \"([^\"]*)\"", RegexOptions.Multiline).Groups[1].Value;

    [Theory]
    [InlineData("guid")]
    [InlineData("name")]
    [InlineData("version")]
    [InlineData("targetAbi")]
    public void ManifestsAgree(string key) => Assert.Equal(Yaml(key), Meta.GetProperty(key).GetString());

    [Fact]
    public void TargetsJellyfin124() => Assert.Equal("12.4.0.0", Yaml("targetAbi"));

    [Fact]
    public void VersionMatchesAssembly()
        => Assert.Equal(Yaml("version"), typeof(Plugin).Assembly.GetName().Version!.ToString());
}
