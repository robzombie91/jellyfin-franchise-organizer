namespace Jellyfin.Plugin.FranchiseOrganizer.Library;

/// <summary>A Jellyfin library (top-level library folder) as it exists now.</summary>
/// <param name="Id">The library's item ID. It is derived from the library's name, so it CHANGES when the library is renamed.</param>
/// <param name="Name">Display name.</param>
/// <param name="Locations">The media paths the library covers; these survive a rename.</param>
public sealed record LibraryInfo(Guid Id, string Name, IReadOnlyList<string> Locations);

/// <summary>A display library an administrator chose: the ID at that time, plus what identifies the library across a rename.</summary>
/// <param name="Id">Library ID when chosen.</param>
/// <param name="Name">Name when chosen (informational).</param>
/// <param name="Locations">Media paths when chosen: used to follow the library if its ID changed because it was renamed.</param>
public sealed record DisplayLibrary(Guid Id, string? Name = null, IReadOnlyList<string>? Locations = null)
{
    /// <summary>Finds the library now: by ID, else (renamed) by identical media paths. Null if it no longer exists.</summary>
    /// <param name="current">All libraries.</param>
    /// <returns>The library or null.</returns>
    public LibraryInfo? Resolve(IReadOnlyList<LibraryInfo> current)
        => current.FirstOrDefault(l => l.Id == Id)
            ?? (Locations is { Count: > 0 } paths ? current.FirstOrDefault(l => l.Locations.Count == paths.Count && l.Locations.Order(StringComparer.Ordinal).SequenceEqual(paths.Order(StringComparer.Ordinal))) : null);

    /// <summary>Resolves a chosen list: the IDs that exist now (renamed libraries followed) and how many are gone.</summary>
    /// <param name="chosen">Chosen libraries.</param>
    /// <param name="current">All libraries.</param>
    /// <param name="gone">How many could not be found.</param>
    /// <returns>Current IDs, distinct.</returns>
    public static IReadOnlyList<Guid> ResolveAll(IEnumerable<DisplayLibrary> chosen, IReadOnlyList<LibraryInfo> current, out int gone)
    {
        var found = new List<Guid>();
        gone = 0;
        foreach (var c in chosen)
        {
            if (c.Resolve(current) is { } l) { if (!found.Contains(l.Id)) { found.Add(l.Id); } } else { gone++; }
        }

        return found;
    }
}
