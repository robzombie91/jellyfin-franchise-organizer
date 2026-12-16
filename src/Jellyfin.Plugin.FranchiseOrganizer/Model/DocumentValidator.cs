namespace Jellyfin.Plugin.FranchiseOrganizer.Model;

/// <summary>Structural validation applied on every load and before every write.</summary>
public static class DocumentValidator
{
    /// <summary>Longest accepted franchise or view name.</summary>
    public const int MaxNameLength = 200;

    /// <summary>Most nodes one view may hold.</summary>
    public const int MaxNodes = 500;

    /// <summary>Most views one franchise may hold.</summary>
    public const int MaxViews = 20;

    /// <summary>Most entry overrides one view may hold.</summary>
    public const int MaxEntryOverrides = 5000;

    /// <summary>Largest sort position accepted.</summary>
    public const double MaxPosition = 1_000_000;

    /// <summary>Highest season number: seasons numbered by year (2019) are common.</summary>
    public const int MaxSeasonNumber = 9999;

    /// <summary>Highest episode number accepted in anchors, ranges and entry overrides.</summary>
    public const int MaxEpisodeNumber = 99999;

    /// <summary>Lowest season key: unnumbered seasons are numbered -1, -2, ... in Jellyfin's order.</summary>
    public const int MinSeasonKey = -1000;

    /// <summary>Returns the first problem found, or null if the document is valid.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="expectedId">ID the document must carry.</param>
    /// <returns>Problem description or null.</returns>
    public static string? Validate(FranchiseDocument doc, Guid expectedId)
    {
        // Deserialization can put null into non-nullable members, so check each one.
        if (doc.SchemaVersion is < FranchiseDocument.OldestSchemaVersion or > FranchiseDocument.CurrentSchemaVersion) { return "unsupported schemaVersion"; }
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
        if (doc.Views.Count is 0 or > MaxViews) { return "a franchise needs between 1 and 20 views"; }

        if (doc.Views.All(v => v.Hidden) || doc.Views[0].Hidden) { return "the default viewing order must be visible"; }

        var kinds = doc.Sources.ToDictionary(x => x.Id, x => x.Ref.Kind);
        foreach (var view in doc.Views)
        {
            if (view.Nodes.Any(n => n is null || n.Id == Guid.Empty) || view.Nodes.OfType<GroupNode>().Any(g => g.Children is null || g.Children.Any(c => c is null || c.Id == Guid.Empty))) { return "invalid node"; }
            var all = view.All().ToList();
            var nodes = all.Select(n => n.Id).ToHashSet();
            if (nodes.Count != all.Count) { return "duplicate node id"; }
            if (all.Count > MaxNodes) { return "too many nodes"; }
            foreach (var node in all)
            {
                if (ViewNodes.SourceOf(node) is { } source)
                {
                    if (!kinds.TryGetValue(source, out var kind)) { return "node refers to unknown source"; }
                    var fits = node switch { ItemNode => kind is MediaKind.Movie or MediaKind.Episode, _ => kind == MediaKind.Series };
                    if (!fits) { return "node refers to a source of the wrong kind"; }
                }

                if ((node is GroupNode g && (!ValidName(g.Name) || !Enum.IsDefined(g.Kind)))
                    || (node is ItemNode i && !Enum.IsDefined(i.Category))
                    || (node is SeasonNode s && (s.SeasonNumber is < MinSeasonKey or > MaxSeasonNumber || !ValidRange(s.FirstEpisode, s.LastEpisode)))
                    || (node is ItemNode { Anchor: { } a } && (!kinds.TryGetValue(a.SourceId, out var anchorKind) || anchorKind != MediaKind.Series || a.Season is < MinSeasonKey or > MaxSeasonNumber || a.Episode is < 0 or > 99999 || !Enum.IsDefined(a.Placement))))
                {
                    return "invalid node";
                }
            }

            var seriesNodes = view.Nodes.OfType<SeriesNode>().Select(n => n.Id).ToHashSet();
            if (view.SectionOverrides.Any(o => o?.Key is null || !nodes.Contains(o.Key.NodeId) || o.Key.SeasonNumber is < MinSeasonKey or > MaxSeasonNumber
                || (o.Key.SeasonNumber is not null && !seriesNodes.Contains(o.Key.NodeId)))) { return "override refers to unknown section"; }
            if (view.SectionOverrides.Any(o => o.DisplayName is { } n && !ValidName(n) || o.DisplayNumber is < 0 or > 99999)) { return "invalid override"; }
            if (view.SectionOverrides.Select(o => o.Key).Distinct().Count() != view.SectionOverrides.Count) { return "duplicate section override"; }
            if (view.SectionOverrides.Any(o => o.Position is { } p && (!double.IsFinite(p) || Math.Abs(p) > MaxPosition))) { return "invalid position"; }
            if (!Enum.IsDefined(view.Ordering) || view.EntryOverrides is null) { return "invalid view"; }
            if (view.EntryOverrides.Count > MaxEntryOverrides) { return "too many entry overrides"; }
            var byId = all.ToDictionary(x => x.Id);
            foreach (var entry in view.EntryOverrides)
            {
                if (entry?.Key is null || !byId.TryGetValue(entry.Key.NodeId, out var owner)) { return "entry override refers to an unknown entry"; }
                var shaped = owner switch
                {
                    ItemNode => entry.Key.Season is null && entry.Key.Episode is null,
                    SeriesNode or SeasonNode => entry.Key.Season is >= MinSeasonKey and <= MaxSeasonNumber && entry.Key.Episode is >= 0 and <= 99999,
                    _ => false
                };
                if (!shaped) { return "entry override has the wrong shape for its node"; }
                if (entry.Date is { } d && (d.Year < 1900 || d.Year > 2200)) { return "entry override date out of range"; }
            }

            if (view.EntryOverrides.Select(e => e.Key).Distinct().Count() != view.EntryOverrides.Count) { return "duplicate entry override"; }
        }

        return null;
    }

    /// <summary>Whether an episode range is usable: each end within 0 to <see cref="MaxEpisodeNumber"/>, and the first not after the last.</summary>
    /// <param name="first">First episode, or null for the start of the season.</param>
    /// <param name="last">Last episode, or null for the end of the season.</param>
    /// <returns>True if usable.</returns>
    public static bool ValidRange(int? first, int? last)
        => first is null or (>= 0 and <= MaxEpisodeNumber) && last is null or (>= 0 and <= MaxEpisodeNumber) && (first is null || last is null || first <= last);

    /// <summary>Whether a name is usable.</summary>
    /// <param name="name">Name.</param>
    /// <returns>True if usable.</returns>
    public static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength;
}
