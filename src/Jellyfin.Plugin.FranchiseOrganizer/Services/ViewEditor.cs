using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;

namespace Jellyfin.Plugin.FranchiseOrganizer.Services;

/// <summary>Request to add a node.</summary>
/// <param name="Type">series, season, item or group.</param>
/// <param name="ItemId">Library item for series, season and item nodes.</param>
/// <param name="SeasonNumber">Season for a season node.</param>
/// <param name="Category">Label for an item node.</param>
/// <param name="Name">Name of a group.</param>
/// <param name="GroupKind">Kind of a group.</param>
/// <param name="ParentGroupId">Group to add an item node to; null for the top level.</param>
/// <param name="Index">Position in the parent; null for the end.</param>
public record AddNodeRequest(string? Type, Guid? ItemId, int? SeasonNumber, EntryCategory? Category, string? Name, GroupKind? GroupKind, Guid? ParentGroupId, int? Index);

/// <summary>Request to move a node.</summary>
/// <param name="ParentGroupId">Target group for an item node; null for the top level.</param>
/// <param name="Index">Target position; null for the end.</param>
public record MoveNodeRequest(Guid? ParentGroupId, int? Index);

/// <summary>Request to set a section override. Sending nothing set removes it.</summary>
/// <param name="NodeId">Node.</param>
/// <param name="SeasonNumber">Season of a series node.</param>
/// <param name="DisplayName">Virtual name.</param>
/// <param name="DisplayNumber">Virtual number.</param>
/// <param name="Position">Sort position.</param>
/// <param name="Hidden">Hide the section.</param>
public record SetOverrideRequest(Guid NodeId, int? SeasonNumber, string? DisplayName, int? DisplayNumber, double? Position, bool? Hidden);

/// <summary>Request to create a view.</summary>
/// <param name="Name">Name.</param>
/// <param name="Presentation">Default presentation.</param>
/// <param name="CopyFromViewId">View whose nodes and overrides are copied.</param>
public record CreateViewRequest(string? Name, Presentation? Presentation, Guid? CopyFromViewId);

/// <summary>Request to change a view.</summary>
/// <param name="Name">New name.</param>
/// <param name="Presentation">New default presentation.</param>
public record UpdateViewRequest(string? Name, Presentation? Presentation);

/// <summary>
/// Edits views as pure functions over a document. Nothing here touches Jellyfin media or metadata: entries
/// reference existing items. Every result is validated again when the store writes it.
/// </summary>
public sealed class ViewEditor
{
    private readonly ILibraryGateway _library;

    /// <summary>Initializes a new instance of the <see cref="ViewEditor"/> class.</summary>
    /// <param name="library">Library lookups.</param>
    public ViewEditor(ILibraryGateway library)
    {
        _library = library;
    }

    /// <summary>The node that lists a source, as when a source is added to a franchise.</summary>
    /// <param name="source">Source.</param>
    /// <returns>A new node.</returns>
    public static ViewNode NodeFor(FranchiseSource source) => source.Ref.Kind switch
    {
        MediaKind.Series => new SeriesNode { Id = Guid.NewGuid(), SourceId = source.Id },
        MediaKind.Movie => new ItemNode { Id = Guid.NewGuid(), SourceId = source.Id, Category = EntryCategory.Movie },
        _ => new ItemNode { Id = Guid.NewGuid(), SourceId = source.Id, Category = EntryCategory.Other }
    };

    /// <summary>Nodes without the ones that refer to sources outside the given set.</summary>
    /// <param name="nodes">Nodes.</param>
    /// <param name="keep">Sources to keep.</param>
    /// <returns>Remaining nodes.</returns>
    public static IEnumerable<ViewNode> WithoutSources(IEnumerable<ViewNode> nodes, ISet<Guid> keep)
        => nodes
            .Where(n => ViewNodes.SourceOf(n) is not { } s || keep.Contains(s))
            .Select(n => n is GroupNode g ? g with { Children = g.Children.Where(c => keep.Contains(c.SourceId)).ToList() } : n);

    /// <summary>The view without overrides of sections that no longer exist.</summary>
    /// <param name="view">View.</param>
    /// <returns>Pruned view.</returns>
    public static FranchiseView Pruned(FranchiseView view)
    {
        var all = view.All().ToList();
        var series = view.Nodes.OfType<SeriesNode>().Select(n => n.Id).ToHashSet();
        var nodes = all.Select(n => n.Id).ToHashSet();
        return view with { SectionOverrides = view.SectionOverrides.Where(o => nodes.Contains(o.Key.NodeId) && (o.Key.SeasonNumber is null || series.Contains(o.Key.NodeId))).ToList() };
    }

    /// <summary>Removes sources that no node of any view refers to.</summary>
    /// <param name="doc">Document.</param>
    /// <returns>Document.</returns>
    public static FranchiseDocument WithoutUnusedSources(FranchiseDocument doc)
    {
        var used = doc.Views.SelectMany(v => v.All()).Select(ViewNodes.SourceOf).OfType<Guid>().ToHashSet();
        return doc with { Sources = doc.Sources.Where(s => used.Contains(s.Id)).ToList() };
    }

    /// <summary>Adds a view.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="request">Request.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument CreateView(FranchiseDocument doc, CreateViewRequest request)
    {
        if (!DocumentValidator.ValidName(request.Name)) { throw Invalid($"A name of 1 to {DocumentValidator.MaxNameLength} characters is required."); }
        var copy = request.CopyFromViewId is { } from ? Find(doc, from) : null;
        var view = new FranchiseView
        {
            Id = Guid.NewGuid(),
            Name = request.Name!.Trim(),
            Presentation = request.Presentation ?? copy?.Presentation ?? Presentation.Grouped,
            Nodes = copy is null ? [] : Clone(copy.Nodes, out var ids),
            SectionOverrides = []
        };
        if (copy is not null)
        {
            // Node IDs are new, so overrides are carried over through the old-to-new map.
            var map = Map(copy.Nodes, view.Nodes);
            view = view with { SectionOverrides = copy.SectionOverrides.Where(o => map.ContainsKey(o.Key.NodeId)).Select(o => o with { Key = o.Key with { NodeId = map[o.Key.NodeId] } }).ToList() };
        }

        return doc with { Views = [.. doc.Views, view] };
    }

    /// <summary>Renames a view or changes its default presentation.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="request">Request.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument UpdateView(FranchiseDocument doc, Guid viewId, UpdateViewRequest request)
    {
        var view = Find(doc, viewId);
        if (request.Name is not null && !DocumentValidator.ValidName(request.Name)) { throw Invalid("Invalid name."); }
        return Replace(doc, view with { Name = request.Name?.Trim() ?? view.Name, Presentation = request.Presentation ?? view.Presentation });
    }

    /// <summary>Deletes a view. The last one cannot be deleted.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument DeleteView(FranchiseDocument doc, Guid viewId)
    {
        Find(doc, viewId);
        if (doc.Views.Count == 1) { throw Invalid("The last view cannot be deleted."); }
        return WithoutUnusedSources(doc with { Views = doc.Views.Where(v => v.Id != viewId).ToList() });
    }

    /// <summary>Adds a node, adding a source for its item if the franchise does not have one yet.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="request">Request.</param>
    /// <param name="canSee">Whether the caller may reference an item.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument AddNode(FranchiseDocument doc, Guid viewId, AddNodeRequest request, Func<Guid, bool> canSee)
    {
        var view = Find(doc, viewId);
        ViewNode node;
        switch (request.Type?.ToLowerInvariant())
        {
            case "group":
                if (request.ParentGroupId is not null) { throw Invalid("Groups cannot be nested."); }
                if (!DocumentValidator.ValidName(request.Name)) { throw Invalid($"A group name of 1 to {DocumentValidator.MaxNameLength} characters is required."); }
                node = new GroupNode { Id = Guid.NewGuid(), Name = request.Name?.Trim() ?? string.Empty, Kind = request.GroupKind ?? GroupKind.Category, Children = [] };
                break;
            case "series":
                (doc, var seriesSource) = EnsureSource(doc, request.ItemId, MediaKind.Series, canSee);
                if (request.ParentGroupId is not null) { throw Invalid("Only items can be placed in a group."); }
                node = new SeriesNode { Id = Guid.NewGuid(), SourceId = seriesSource };
                break;
            case "season":
                (doc, var seasonSource) = EnsureSource(doc, request.ItemId, MediaKind.Series, canSee);
                if (request.SeasonNumber is not { } number) { throw Invalid("A season number is required."); }
                if (request.ParentGroupId is not null) { throw Invalid("Only items can be placed in a group."); }
                node = new SeasonNode { Id = Guid.NewGuid(), SourceId = seasonSource, SeasonNumber = number };
                break;
            case "item":
                (doc, var itemSource) = EnsureSource(doc, request.ItemId, null, canSee);
                var kind = doc.Sources.First(s => s.Id == itemSource).Ref.Kind;
                if (kind == MediaKind.Series) { throw Invalid("A series is added with type \"series\" or \"season\"."); }
                node = new ItemNode { Id = Guid.NewGuid(), SourceId = itemSource, Category = request.Category ?? (kind == MediaKind.Movie ? EntryCategory.Movie : EntryCategory.Other) };
                break;
            default:
                throw Invalid("Type must be series, season, item or group.");
        }

        view = Find(doc, viewId);
        if (view.All().Any(n => n.GetType() == node.GetType() && Same(n, node))) { throw Invalid("This entry is already in the view."); }
        return Replace(doc, Insert(view, node, request.ParentGroupId, request.Index));
    }

    /// <summary>Removes a node (and a group's items), then sources nothing refers to.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Node.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument RemoveNode(FranchiseDocument doc, Guid viewId, Guid nodeId)
    {
        var view = Find(doc, viewId);
        _ = view.All().FirstOrDefault(n => n.Id == nodeId) ?? throw new FranchiseException(FranchiseError.NotFound, "Node not found.");
        var nodes = view.Nodes.Where(n => n.Id != nodeId).Select(n => n is GroupNode g ? g with { Children = g.Children.Where(c => c.Id != nodeId).ToList() } : n).ToList();
        return WithoutUnusedSources(Replace(doc, Pruned(view with { Nodes = nodes })));
    }

    /// <summary>Moves a node within the view. Items may move between groups and the top level.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Node.</param>
    /// <param name="request">Target.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument MoveNode(FranchiseDocument doc, Guid viewId, Guid nodeId, MoveNodeRequest request)
    {
        var view = Find(doc, viewId);
        var node = view.All().FirstOrDefault(n => n.Id == nodeId) ?? throw new FranchiseException(FranchiseError.NotFound, "Node not found.");
        var without = view.Nodes.Where(n => n.Id != nodeId).Select(n => n is GroupNode g ? g with { Children = g.Children.Where(c => c.Id != nodeId).ToList() } : n).ToList();
        return Replace(doc, Insert(view with { Nodes = without }, node, request.ParentGroupId, request.Index));
    }

    /// <summary>Sets, replaces or removes the override of a section.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="request">Override.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument SetOverride(FranchiseDocument doc, Guid viewId, SetOverrideRequest request)
    {
        var view = Find(doc, viewId);
        var key = new SectionKey(request.NodeId, request.SeasonNumber);
        var rest = view.SectionOverrides.Where(o => o.Key != key).ToList();
        var name = string.IsNullOrWhiteSpace(request.DisplayName) ? null : request.DisplayName.Trim();
        if (name is not null || request.DisplayNumber is not null || request.Position is not null || request.Hidden == true)
        {
            rest.Add(new SectionOverride { Key = key, DisplayName = name, DisplayNumber = request.DisplayNumber, Position = request.Position, Hidden = request.Hidden == true });
        }

        return Replace(doc, view with { SectionOverrides = rest });
    }

    private static FranchiseView Find(FranchiseDocument doc, Guid viewId)
        => doc.Views.FirstOrDefault(v => v.Id == viewId) ?? throw new FranchiseException(FranchiseError.NotFound, "View not found.");

    private static FranchiseDocument Replace(FranchiseDocument doc, FranchiseView view)
        => doc with { Views = doc.Views.Select(v => v.Id == view.Id ? view : v).ToList() };

    private static bool Same(ViewNode a, ViewNode b) => (a, b) switch
    {
        (SeriesNode x, SeriesNode y) => x.SourceId == y.SourceId,
        (SeasonNode x, SeasonNode y) => x.SourceId == y.SourceId && x.SeasonNumber == y.SeasonNumber,
        (ItemNode x, ItemNode y) => x.SourceId == y.SourceId,
        _ => false
    };

    private static FranchiseView Insert(FranchiseView view, ViewNode node, Guid? parentGroupId, int? index)
    {
        if (parentGroupId is not { } parent)
        {
            var list = view.Nodes.ToList();
            list.Insert(Math.Clamp(index ?? list.Count, 0, list.Count), node);
            return view with { Nodes = list };
        }

        if (node is not ItemNode item) { throw Invalid("Only items can be placed in a group."); }
        if (view.Nodes.OfType<GroupNode>().All(g => g.Id != parent)) { throw new FranchiseException(FranchiseError.NotFound, "Group not found."); }
        return view with
        {
            Nodes = view.Nodes.Select(n =>
            {
                if (n is not GroupNode g || g.Id != parent) { return n; }
                var children = g.Children.ToList();
                children.Insert(Math.Clamp(index ?? children.Count, 0, children.Count), item);
                return g with { Children = children };
            }).ToList()
        };
    }

    private (FranchiseDocument Doc, Guid SourceId) EnsureSource(FranchiseDocument doc, Guid? itemId, MediaKind? kind, Func<Guid, bool> canSee)
    {
        if (itemId is not { } id) { throw Invalid("An itemId is required."); }

        // The same message for absent, hidden and wrong-kind items reveals nothing.
        if (_library.GetById(id) is not { } item || !canSee(id) || (kind is { } wanted && item.Kind != wanted))
        {
            throw Invalid($"Item {id:N} is not an accessible {(kind?.ToString() ?? "series, movie or episode").ToLowerInvariant()}.");
        }

        if (doc.Sources.FirstOrDefault(s => s.Ref.LastItemId == id && s.Ref.Kind == item.Kind) is { } existing)
        {
            return (doc, existing.Id);
        }

        if (doc.Sources.Count >= FranchiseEditor.MaxSources) { throw Invalid($"At most {FranchiseEditor.MaxSources} sources are allowed."); }
        var source = new FranchiseSource { Id = Guid.NewGuid(), Ref = item.ToRef() };
        return (doc with { Sources = [.. doc.Sources, source] }, source.Id);
    }

    private static List<ViewNode> Clone(IReadOnlyList<ViewNode> nodes, out int count)
    {
        count = nodes.Count;
        return nodes.Select(n => n switch
        {
            GroupNode g => (ViewNode)(g with { Id = Guid.NewGuid(), Children = g.Children.Select(c => c with { Id = Guid.NewGuid() }).ToList() }),
            SeriesNode s => s with { Id = Guid.NewGuid() },
            SeasonNode s => s with { Id = Guid.NewGuid() },
            ItemNode i => i with { Id = Guid.NewGuid() },
            _ => n
        }).ToList();
    }

    private static Dictionary<Guid, Guid> Map(IReadOnlyList<ViewNode> from, IReadOnlyList<ViewNode> to)
    {
        var map = new Dictionary<Guid, Guid>();
        for (var i = 0; i < from.Count; i++)
        {
            map[from[i].Id] = to[i].Id;
            if (from[i] is GroupNode a && to[i] is GroupNode b)
            {
                for (var c = 0; c < a.Children.Count; c++) { map[a.Children[c].Id] = b.Children[c].Id; }
            }
        }

        return map;
    }

    private static FranchiseException Invalid(string message) => new(FranchiseError.Invalid, message);
}
