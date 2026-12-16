using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Runs only when <c>RELEASE_PACKAGE</c> names a release zip; skipped otherwise.</summary>
public sealed class ReleaseFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="ReleaseFactAttribute"/> class.</summary>
    public ReleaseFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RELEASE_PACKAGE")))
        {
            Skip = "Set RELEASE_PACKAGE to a release zip to compare it with this build.";
        }
    }
}

/// <summary>
/// The plugin in a release zip must be this source: the same assembly identity, the same types and members, and the same
/// embedded web client, byte for byte. (A rebuild with another SDK is not byte-identical, so the IL itself is not compared.)
/// </summary>
public class ReleasePackageTests
{
    private const string Dll = "Jellyfin.Plugin.FranchiseOrganizer.dll";

    private static byte[] Entry(string name)
    {
        using var zip = ZipFile.OpenRead(Environment.GetEnvironmentVariable("RELEASE_PACKAGE")!);
        using var stream = zip.GetEntry(name)!.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static (string Identity, List<string> Members, SortedDictionary<string, string> Resources) Describe(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var assembly = md.GetAssemblyDefinition();
        var identity = $"{md.GetString(assembly.Name)} {assembly.Version}";

        var members = new List<string>();
        foreach (var handle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(handle);
            var name = $"{md.GetString(type.Namespace)}.{md.GetString(type.Name)}";
            members.Add(name);
            members.AddRange(type.GetMethods().Select(m => md.GetMethodDefinition(m)).Select(m => $"{name}::{md.GetString(m.Name)}({m.GetParameters().Count}) {m.Attributes}"));
            members.AddRange(type.GetFields().Select(f => md.GetFieldDefinition(f)).Select(f => $"{name}.{md.GetString(f.Name)} {f.Attributes}"));
            members.AddRange(type.GetProperties().Select(p => $"{name}.{md.GetString(md.GetPropertyDefinition(p).Name)}"));
        }

        // Compiler-generated names (closures, state machines) differ between compiler versions; the rest must match.
        members = members.Where(m => !m.Contains('<', StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();

        var resources = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var directory = pe.PEHeaders.CorHeader!.ResourcesDirectory;
        foreach (var handle in md.ManifestResources)
        {
            var resource = md.GetManifestResource(handle);
            var data = pe.GetSectionData(directory.RelativeVirtualAddress + (int)resource.Offset).GetReader();
            var bytes = data.ReadBytes(data.ReadInt32());
            resources[md.GetString(resource.Name)] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }

        return (identity, members, resources);
    }

    [ReleaseFact]
    public void ThePackagedPluginIsThisSource()
    {
        var packaged = Describe(Entry(Dll));
        var built = Describe(File.ReadAllBytes(typeof(Plugin).Assembly.Location));

        Assert.Equal(built.Identity, packaged.Identity);
        Assert.Equal(built.Resources, packaged.Resources);
        Assert.Equal(built.Members, packaged.Members);
    }

    [ReleaseFact]
    public void ThePackagedManifestDescribesThisPlugin()
    {
        var meta = JsonDocument.Parse(Entry("meta.json")).RootElement;
        Assert.Equal("c0f4c2a7-5d0e-4a53-9a63-1f6b7a9d2e48", meta.GetProperty("guid").GetString()); // Plugin.Id; verify-release.mjs checks Plugin.cs
        Assert.Equal(typeof(Plugin).Assembly.GetName().Version!.ToString(), meta.GetProperty("version").GetString());
        Assert.Equal("12.4.0.0", meta.GetProperty("targetAbi").GetString());
        Assert.Equal(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "meta.json")), System.Text.Encoding.UTF8.GetString(Entry("meta.json")));
    }
}
