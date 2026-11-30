using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.FranchiseOrganizer.Model;

/// <summary>One franchise as persisted (schema v1). The plugin stores references, never media metadata.</summary>
public sealed record FranchiseDocument
{
    /// <summary>The schema version this build reads and writes.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Gets the schema version.</summary>
    public required int SchemaVersion { get; init; }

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
}

/// <summary>A node of a view. Later node types (movies, categories, date windows) are added as derived types.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SeriesNode), "series")]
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

/// <summary>Stable identity of a section of a flat view. Independent of season item IDs.</summary>
/// <param name="NodeId">Node that produces the section.</param>
/// <param name="SeasonNumber">Season number, or null for the node itself.</param>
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

    /// <summary>Gets the ordering position. Its semantics are defined in Phase 4.</summary>
    public double? Position { get; init; }

    /// <summary>Gets a value indicating whether the section is hidden.</summary>
    public bool Hidden { get; init; }
}
