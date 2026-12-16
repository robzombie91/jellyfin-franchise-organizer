using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.FranchiseOrganizer.Model;

/// <summary>One franchise as persisted (schema v1). The plugin stores references, never media metadata.</summary>
public sealed record FranchiseDocument
{
    /// <summary>The newest schema version this build reads and can write. A file is written with the lowest version its content needs (<see cref="RequiredSchema"/>).</summary>
    public const int CurrentSchemaVersion = 4;

    /// <summary>The oldest schema version this build reads.</summary>
    public const int OldestSchemaVersion = 1;

    /// <summary>Gets the schema version.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>
    /// The lowest schema version that can hold this content: 1 for series sources with series nodes only, 2 once a view uses
    /// season, item or group nodes or episode sources, 3 once it uses anchors, entry overrides or a chronological default, 4 once a season
    /// entry is limited to a range of episodes (an older build would ignore the range and show the whole season).
    /// </summary>
    /// <param name="doc">Document.</param>
    /// <returns>1, 2, 3 or 4.</returns>
    public static int RequiredSchema(FranchiseDocument doc)
    {
        var views = doc.Views ?? [];
        if (views.Any(v => v.All().OfType<SeasonNode>().Any(s => s.IsRanged)))
        {
            return 4;
        }

        if (views.Any(v => v.Ordering != ViewOrdering.Manual || v.EntryOverrides.Count > 0 || v.All().OfType<ItemNode>().Any(i => i.Anchor is not null)))
        {
            return 3;
        }

        return views.Any(v => v.All().Any(n => n is not SeriesNode)) || (doc.Sources ?? []).Any(s => s.Ref.Kind == MediaKind.Episode) ? 2 : 1;
    }

    /// <summary>Gets the franchise ID, which is also the file name.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the revision, incremented on every write (D-014).</summary>
    public long Revision { get; init; }

    /// <summary>Gets the franchise name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the ID of the projected BoxSet (D-013, D-017).</summary>
    public Guid? CollectionId { get; init; }

    /// <summary>Gets the referenced media, in franchise order.</summary>
    public required IReadOnlyList<FranchiseSource> Sources { get; init; }

    /// <summary>Gets the views.</summary>
    public required IReadOnlyList<FranchiseView> Views { get; init; }
}

/// <summary>A media item the franchise draws from.</summary>
public sealed record FranchiseSource
{
    /// <summary>Gets the plugin-assigned ID, stable when the reference is re-pointed.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the durable reference.</summary>
    public required MediaRef Ref { get; init; }
}

/// <summary>Kind of referenced item.</summary>
public enum MediaKind
{
    /// <summary>A television series.</summary>
    Series,

    /// <summary>A movie.</summary>
    Movie,

    /// <summary>An episode.</summary>
    Episode
}

/// <summary>Durable reference to a library item (D-003).</summary>
public sealed record MediaRef
{
    /// <summary>Gets the expected item kind.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>Gets the last known item ID. A hint that must be verified (D-010).</summary>
    public required Guid LastItemId { get; init; }

    /// <summary>Gets the last known path.</summary>
    public string? Path { get; init; }

    /// <summary>Gets the identity provider IDs (Tmdb, Tvdb, Imdb).</summary>
    public required IReadOnlyDictionary<string, string> ProviderIds { get; init; }

    /// <summary>Gets the title when captured, for reporting missing media only.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the year when captured, for reporting missing media only.</summary>
    public int? Year { get; init; }
}

/// <summary>Default presentation of a view.</summary>
public enum Presentation
{
    /// <summary>Series, then their seasons.</summary>
    Grouped,

    /// <summary>Seasons of all sources directly under the franchise (D-020).</summary>
    Flat
}

/// <summary>A viewing order over the franchise's sources.</summary>
public sealed record FranchiseView
{
    /// <summary>Gets the view ID.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the view name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the default presentation.</summary>
    public required Presentation Presentation { get; init; }

    /// <summary>Gets the nodes.</summary>
    public required IReadOnlyList<ViewNode> Nodes { get; init; }

    /// <summary>Gets the per-section exceptions.</summary>
    public required IReadOnlyList<SectionOverride> SectionOverrides { get; init; }

    /// <summary>Gets how the timeline of this view is ordered by default.</summary>
    public ViewOrdering Ordering { get; init; } = ViewOrdering.Manual;

    /// <summary>Gets the per-entry exceptions: a sort date or a hidden episode.</summary>
    public IReadOnlyList<EntryOverride> EntryOverrides { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether this order is left out of the viewing-order selector that users see (Phase 9.4.1). A presentation choice only: nothing is deleted
    /// and administrators still edit and preview it. Written only when true, so documents without hidden orders are unchanged. The default (first) order is never hidden.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; init; }
}

/// <summary>How a view's timeline is ordered.</summary>
public enum ViewOrdering
{
    /// <summary>By the order of the view: sections, then entries within them (D-033).</summary>
    Manual,

    /// <summary>By date, with the same manual structure breaking ties (D-033).</summary>
    Chronological
}

/// <summary>Whether an anchored item sits after or before its episode.</summary>
public enum AnchorPlacement
{
    /// <summary>After the episode (and after every episode up to its number).</summary>
    After,

    /// <summary>Before the episode (and before every episode from its number).</summary>
    Before
}

/// <summary>
/// Places an item between the episodes of a series by number, so it stays put when episodes are renamed,
/// added or missing: it sits after the last episode numbered up to (or before the first numbered from) the anchor.
/// </summary>
/// <param name="SourceId">Series source.</param>
/// <param name="Season">Season number; negative for an unnumbered season.</param>
/// <param name="Episode">Episode number.</param>
/// <param name="Placement">Side of the episode.</param>
public sealed record EpisodeAnchor(Guid SourceId, int Season, int Episode, AnchorPlacement Placement);

/// <summary>Identity of one entry of the timeline for overrides.</summary>
/// <param name="NodeId">Node. For an item node, no season or episode.</param>
/// <param name="Season">Season number for an episode of a series or season node.</param>
/// <param name="Episode">Episode number.</param>
public sealed record EntryKey(Guid NodeId, int? Season, int? Episode);

/// <summary>A sort date, or a hidden flag, for one entry. Never written to Jellyfin.</summary>
public sealed record EntryOverride
{
    /// <summary>Gets the entry.</summary>
    public required EntryKey Key { get; init; }

    /// <summary>Gets the date used for chronological ordering instead of Jellyfin's.</summary>
    public DateTime? Date { get; init; }

    /// <summary>Gets a value indicating whether the entry is left out of the timeline.</summary>
    public bool Hidden { get; init; }
}

/// <summary>A node of a view. Later node types (movies, categories, date windows) are added as derived types.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SeriesNode), "series")]
[JsonDerivedType(typeof(SeasonNode), "season")]
[JsonDerivedType(typeof(ItemNode), "item")]
[JsonDerivedType(typeof(GroupNode), "group")]
public abstract record ViewNode
{
    /// <summary>Gets the node ID.</summary>
    public required Guid Id { get; init; }
}

/// <summary>All seasons of one series source, discovered at run time.</summary>
public sealed record SeriesNode : ViewNode
{
    /// <summary>Gets the referenced source.</summary>
    public required Guid SourceId { get; init; }
}

/// <summary>
/// One season of a series source, or a range of its episodes. It is a section of its own, shown beside other seasons or entries, so a season
/// can be split into several entries (episodes 1–12, a film, episodes 13–24) or interleaved with another series.
/// </summary>
public sealed record SeasonNode : ViewNode
{
    /// <summary>Gets the referenced series source.</summary>
    public required Guid SourceId { get; init; }

    /// <summary>Gets the season number.</summary>
    public required int SeasonNumber { get; init; }

    /// <summary>
    /// Gets the first episode number the entry shows; null starts at the beginning of the season. Written only when set, so documents
    /// without ranges are unchanged (schema 4).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FirstEpisode { get; init; }

    /// <summary>Gets the last episode number the entry shows; null runs to the end of the season. Written only when set.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LastEpisode { get; init; }

    /// <summary>Gets a value indicating whether the entry shows only part of its season.</summary>
    [JsonIgnore]
    public bool IsRanged => FirstEpisode is not null || LastEpisode is not null;

    /// <summary>
    /// Whether an episode file belongs to this entry. A file belongs to the range that holds its first number, so a multi-episode file
    /// (S01E12E13) is never split or shown twice. An episode without a number belongs only to an entry for the whole season.
    /// </summary>
    /// <param name="episode">The file's first episode number.</param>
    /// <returns>True if the entry shows it.</returns>
    public bool Includes(int? episode)
    {
        if (!IsRanged) { return true; }
        return episode is { } n && (FirstEpisode is not { } from || n >= from) && (LastEpisode is not { } to || n <= to);
    }
}

/// <summary>What an administrator calls a standalone entry. Jellyfin does not distinguish these.</summary>
public enum EntryCategory
{
    /// <summary>A movie.</summary>
    Movie,

    /// <summary>A special.</summary>
    Special,

    /// <summary>An original video animation.</summary>
    Ova,

    /// <summary>A short.</summary>
    Short,

    /// <summary>A featurette.</summary>
    Featurette,

    /// <summary>Anything else.</summary>
    Other
}

/// <summary>One playable library item: a movie, or an episode such as a special, placed on its own.</summary>
public sealed record ItemNode : ViewNode
{
    /// <summary>Gets the referenced movie or episode source.</summary>
    public required Guid SourceId { get; init; }

    /// <summary>Gets the administrator's label.</summary>
    public EntryCategory Category { get; init; } = EntryCategory.Other;

    /// <summary>Gets where among a series' episodes the item sits; null places it at its own position in the view.</summary>
    public EpisodeAnchor? Anchor { get; init; }
}

/// <summary>Kind of group.</summary>
public enum GroupKind
{
    /// <summary>A category such as "OVAs".</summary>
    Category,

    /// <summary>A story arc.</summary>
    Arc,

    /// <summary>An era.</summary>
    Era,

    /// <summary>A virtual season made of items from any series or movies.</summary>
    VirtualSeason
}

/// <summary>A named section holding items chosen from anywhere in the library, independent of its hierarchy.</summary>
public sealed record GroupNode : ViewNode
{
    /// <summary>Gets the name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the kind.</summary>
    public required GroupKind Kind { get; init; }

    /// <summary>Gets the items, in order. Groups do not nest.</summary>
    public required IReadOnlyList<ItemNode> Children { get; init; }
}

/// <summary>Helpers over a view's node tree.</summary>
public static class ViewNodes
{
    /// <summary>Every node of a view, including the children of groups.</summary>
    /// <param name="view">View.</param>
    /// <returns>All nodes.</returns>
    public static IEnumerable<ViewNode> All(this FranchiseView view)
        => view.Nodes.SelectMany(n => n is GroupNode g ? new ViewNode[] { g }.Concat(g.Children) : [n]);

    /// <summary>The source a node refers to, if any.</summary>
    /// <param name="node">Node.</param>
    /// <returns>Source ID or null.</returns>
    public static Guid? SourceOf(ViewNode node) => node switch
    {
        SeriesNode s => s.SourceId,
        SeasonNode s => s.SourceId,
        ItemNode i => i.SourceId,
        _ => null
    };

    /// <summary>The series source an item node is anchored to, if any.</summary>
    /// <param name="node">Node.</param>
    /// <returns>Source ID or null.</returns>
    public static Guid? AnchorSourceOf(ViewNode node) => (node as ItemNode)?.Anchor?.SourceId;
}

/// <summary>Stable identity of a section of a flat view. Independent of season item IDs.</summary>
/// <param name="NodeId">Node that produces the section.</param>
/// <param name="SeasonNumber">Season number of a series node, or null for the node itself.</param>
public sealed record SectionKey(Guid NodeId, int? SeasonNumber);

/// <summary>Virtual name, number, position and visibility of one section. Never written to Jellyfin.</summary>
public sealed record SectionOverride
{
    /// <summary>Gets the section.</summary>
    public required SectionKey Key { get; init; }

    /// <summary>Gets the virtual name.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Gets the virtual number.</summary>
    public int? DisplayNumber { get; init; }

    /// <summary>
    /// Gets the sort position, in the same space as the default: a node's index in the view, plus the
    /// season number divided by 1000 for the seasons of a series node (D-033). Compared as decimals.
    /// </summary>
    public double? Position { get; init; }

    /// <summary>Gets a value indicating whether the section is hidden.</summary>
    public bool Hidden { get; init; }
}
