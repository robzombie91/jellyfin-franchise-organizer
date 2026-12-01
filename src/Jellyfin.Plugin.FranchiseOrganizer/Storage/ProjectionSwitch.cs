namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>Persistent flag that stops all collection projection, set by uninstall cleanup.</summary>
public sealed class ProjectionSwitch
{
    private readonly string _path;

    /// <summary>Initializes a new instance of the <see cref="ProjectionSwitch"/> class.</summary>
    /// <param name="root">Plugin data directory.</param>
    public ProjectionSwitch(string root)
    {
        _path = Path.Combine(root, "projection-suspended");
    }

    /// <summary>Gets a value indicating whether projection is suspended.</summary>
    public bool IsSuspended => File.Exists(_path);

    /// <summary>Suspends projection.</summary>
    public void Suspend() => FranchiseStore.WriteAtomic(_path, []);

    /// <summary>Resumes projection.</summary>
    public void Resume() => File.Delete(_path);
}
