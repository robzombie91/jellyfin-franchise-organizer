using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;

namespace Jellyfin.Plugin.FranchiseOrganizer.Services;

/// <summary>One requested member of a franchise.</summary>
/// <param name="SourceId">Existing source to keep, or null for a new one.</param>
/// <param name="ItemId">Series to reference. Required for new sources; re-points an existing one.</param>
public sealed record SourceInput(Guid? SourceId, Guid? ItemId);

/// <summary>Builds new documents from administrator requests.</summary>
public sealed class FranchiseEditor
{
    /// <summary>Most sources one franchise may hold.</summary>
    public const int MaxSources = 100;

    private readonly ILibraryGateway _library;
    private readonly ReferenceResolver _resolver;

    /// <summary>Initializes a new instance of the <see cref="FranchiseEditor"/> class.</summary>
    /// <param name="library">Library lookups.</param>
    /// <param name="resolver">Resolver.</param>
    public FranchiseEditor(ILibraryGateway library, ReferenceResolver resolver)
    {
        _library = library;
        _resolver = resolver;
    }

    /// <summary>A franchise with no members yet, holding one default view.</summary>
    /// <returns>Empty document.</returns>
    public static FranchiseDocument Empty() => new()
    {
        SchemaVersion = FranchiseDocument.CurrentSchemaVersion,
        Id = Guid.NewGuid(),
        Name = string.Empty,
        Sources = [],
        Views = [new FranchiseView { Id = Guid.NewGuid(), Name = "Default", Presentation = Presentation.Grouped, Nodes = [], SectionOverrides = [] }]
    };

    /// <summary>Sets the name and members, preserving views and overrides of retained sources.</summary>
    /// <param name="current">Document being edited.</param>
    /// <param name="name">New name.</param>
    /// <param name="inputs">Complete list of members; omitted sources are removed.</param>
    /// <param name="canSee">Whether the caller may reference an item.</param>
    /// <returns>The edited document.</returns>
    public FranchiseDocument Apply(FranchiseDocument current, string? name, IReadOnlyList<SourceInput?>? inputs, Func<Guid, bool> canSee)
    {
        name = name?.Trim();
        if (!DocumentValidator.ValidName(name))
        {
            throw Invalid($"A name of 1 to {DocumentValidator.MaxNameLength} characters is required.");
        }

        if (inputs is null || inputs.Count is 0 or > MaxSources)
        {
            throw Invalid($"Between 1 and {MaxSources} sources are required.");
        }

        var existing = current.Sources.ToDictionary(s => s.Id);
        var sources = new List<FranchiseSource>();
        foreach (var input in inputs)
        {
            FranchiseSource? kept = null;
            if (input?.SourceId is { } sourceId && !existing.TryGetValue(sourceId, out kept))
            {
                throw Invalid("Unknown source ID.");
            }

            if (input?.ItemId is { } itemId)
            {
                // Same message for "absent" and "hidden", so the response reveals nothing.
                if (_library.GetById(itemId) is not { Kind: MediaKind.Series } item || !canSee(itemId))
                {
                    throw Invalid($"Item {itemId:N} is not an accessible series.");
                }

                sources.Add(new FranchiseSource { Id = kept?.Id ?? Guid.NewGuid(), Ref = item.ToRef() });
            }
            else
            {
                sources.Add(kept ?? throw Invalid("Each source needs a sourceId or an itemId."));
            }
        }

        if (sources.Select(s => s.Id).Distinct().Count() != sources.Count)
        {
            throw Invalid("A source is listed twice.");
        }

        var targets = sources.Select(s => _resolver.Resolve(s.Ref).Item?.Id ?? s.Ref.LastItemId).ToList();
        if (targets.Distinct().Count() != targets.Count)
        {
            throw Invalid("The same series is listed twice.");
        }

        var ids = sources.Select(s => s.Id).ToHashSet();
        var added = sources.Where(s => !existing.ContainsKey(s.Id)).ToList();
        var views = current.Views.Select(view =>
        {
            var nodes = view.Nodes
                .Where(n => n is not SeriesNode series || ids.Contains(series.SourceId))
                .Concat(added.Select(s => new SeriesNode { Id = Guid.NewGuid(), SourceId = s.Id }))
                .ToList();
            var nodeIds = nodes.Select(n => n.Id).ToHashSet();
            return view with { Nodes = nodes, SectionOverrides = view.SectionOverrides.Where(o => nodeIds.Contains(o.Key.NodeId)).ToList() };
        }).ToList();

        return current with { Name = name!, Sources = sources, Views = views };
    }

    private static FranchiseException Invalid(string message) => new(FranchiseError.Invalid, message);
}
