namespace Jellyfin.Plugin.FranchiseOrganizer.Model;

/// <summary>Structural validation applied on every load and before every write.</summary>
public static class DocumentValidator
{
    /// <summary>Longest accepted franchise or view name.</summary>
    public const int MaxNameLength = 200;

    /// <summary>Returns the first problem found, or null if the document is valid.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="expectedId">ID the document must carry.</param>
    /// <returns>Problem description or null.</returns>
    public static string? Validate(FranchiseDocument doc, Guid expectedId)
    {
        // Deserialization can put null into non-nullable members, so check each one.
        if (doc.SchemaVersion != FranchiseDocument.CurrentSchemaVersion) { return "unsupported schemaVersion"; }
        if (doc.Id != expectedId || doc.Id == Guid.Empty) { return "id does not match file"; }
        if (doc.Revision < 1) { return "revision must be positive"; }
        if (!ValidName(doc.Name)) { return "invalid name"; }
        if (doc.Sources is null || doc.Views is null) { return "sources and views are required"; }
        if (doc.Sources.Any(s => s?.Ref?.ProviderIds is null || s.Id == Guid.Empty || !Enum.IsDefined(s.Ref.Kind))) { return "invalid source"; }
        if (doc.Sources.Any(s => s.Ref.ProviderIds.Values.Any(string.IsNullOrWhiteSpace))) { return "empty provider id"; }

        var sources = doc.Sources.Select(s => s.Id).ToHashSet();
        if (sources.Count != doc.Sources.Count) { return "duplicate source id"; }

        if (doc.Views.Any(v => v?.Nodes is null || v.SectionOverrides is null || v.Id == Guid.Empty || !ValidName(v.Name) || !Enum.IsDefined(v.Presentation))) { return "invalid view"; }
        if (doc.Views.Select(v => v.Id).Distinct().Count() != doc.Views.Count) { return "duplicate view id"; }

        foreach (var view in doc.Views)
        {
            if (view.Nodes.Any(n => n is null || n.Id == Guid.Empty)) { return "invalid node"; }
            var nodes = view.Nodes.Select(n => n.Id).ToHashSet();
            if (nodes.Count != view.Nodes.Count) { return "duplicate node id"; }
            if (view.Nodes.OfType<SeriesNode>().Any(n => !sources.Contains(n.SourceId))) { return "node refers to unknown source"; }
            if (view.SectionOverrides.Any(o => o?.Key is null || !nodes.Contains(o.Key.NodeId) || o.Key.SeasonNumber < 0)) { return "override refers to unknown section"; }
            if (view.SectionOverrides.Select(o => o.Key).Distinct().Count() != view.SectionOverrides.Count) { return "duplicate section override"; }
            if (view.SectionOverrides.Any(o => o.Position is { } p && !double.IsFinite(p))) { return "invalid position"; }
        }

        return null;
    }

    /// <summary>Whether a name is usable.</summary>
    /// <param name="name">Name.</param>
    /// <returns>True if usable.</returns>
    public static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength;
}
