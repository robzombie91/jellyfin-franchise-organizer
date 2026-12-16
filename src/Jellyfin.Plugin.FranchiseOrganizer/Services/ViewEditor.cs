using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;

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
/// <param name="AnchorSeriesItemId">Series whose episodes the item sits between (item nodes only).</param>
/// <param name="AnchorSeason">Season of the anchor episode.</param>
/// <param name="AnchorEpisode">Number of the anchor episode.</param>
/// <param name="AnchorPlacement">After or before it.</param>
/// <param name="NodeId">The ID the new node gets, chosen by a draft so later operations of the same draft can refer to it; a new one if omitted.</param>
/// <param name="FirstEpisode">For a season node: the first episode it shows; null from the start of the season.</param>
/// <param name="LastEpisode">For a season node: the last episode it shows; null to the end of the season.</param>
public record AddNodeRequest(string? Type, Guid? ItemId, int? SeasonNumber, EntryCategory? Category, string? Name, GroupKind? GroupKind, Guid? ParentGroupId, int? Index,
    Guid? AnchorSeriesItemId = null, int? AnchorSeason = null, int? AnchorEpisode = null, AnchorPlacement? AnchorPlacement = null, Guid? NodeId = null,
    int? FirstEpisode = null, int? LastEpisode = null);

/// <summary>Request to limit a season entry to a range of episodes. Sending neither end shows the whole season again.</summary>
/// <param name="FirstEpisode">First episode shown; null from the start of the season.</param>
/// <param name="LastEpisode">Last episode shown; null to the end of the season.</param>
public record SetEpisodeRangeRequest(int? FirstEpisode, int? LastEpisode);

/// <summary>Request to anchor an item between the episodes of a series.</summary>
/// <param name="SeriesItemId">The series.</param>
/// <param name="Season">Season of the anchor episode; negative for an unnumbered season.</param>
/// <param name="Episode">Episode number.</param>
/// <param name="Placement">After or before; after if omitted.</param>
public record SetAnchorRequest(Guid SeriesItemId, int Season, int Episode, AnchorPlacement? Placement = null);

/// <summary>Request to set an entry override. Sending nothing set removes it.</summary>
/// <param name="NodeId">Node.</param>
/// <param name="Season">Season, for an episode of a series or season node.</param>
/// <param name="Episode">Episode number.</param>
/// <param name="Date">Sort date.</param>
/// <param name="Hidden">Leave the entry out.</param>
public record SetEntryOverrideRequest(Guid NodeId, int? Season, int? Episode, DateTime? Date, bool? Hidden);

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
/// <param name="Ordering">Default timeline ordering.</param>
/// <param name="ViewId">The ID the new view gets, chosen by a draft so later operations of the same draft can refer to it; a new one if omitted.</param>
public record CreateViewRequest(string? Name, Presentation? Presentation, Guid? CopyFromViewId, ViewOrdering? Ordering = null, Guid? ViewId = null);

/// <summary>Request to change what an entry is called or labelled: the label of an item entry, or the name and kind of a group.</summary>
/// <param name="Category">New label of an item entry.</param>
/// <param name="Name">New name of a group.</param>
/// <param name="GroupKind">New kind of a group.</param>
public record UpdateNodeRequest(EntryCategory? Category, string? Name, GroupKind? GroupKind);

/// <summary>Request to change a view.</summary>
/// <param name="Name">New name.</param>
/// <param name="Presentation">New default presentation.</param>
/// <param name="Ordering">New default timeline ordering.</param>
/// <param name="Hidden">Whether the view is hidden from users (null leaves it as it is). The default view and the last visible one cannot be hidden.</param>
public record UpdateViewRequest(string? Name, Presentation? Presentation, ViewOrdering? Ordering = null, bool? Hidden = null);

/// <summary>
/// Edits views as pure functions over a document. Nothing here touches Jellyfin media or metadata: entries
/// reference existing items. Every result is validated again when the store writes it.
/// </summary>
public sealed class ViewEditor
{
    private readonly ILibraryGateway _library;
    private readonly ReferenceResolver? _resolver;

    /// <summary>Initializes a new instance of the <see cref="ViewEditor"/> class.</summary>
    /// <param name="library">Library lookups.</param>
    /// <param name="resolver">Resolves sources to items, so that two sources for one item count as one. Without it, sources compare by ID.</param>
    public ViewEditor(ILibraryGateway library, ReferenceResolver? resolver = null)
    {
        _library = library;
        _resolver = resolver;
    }

    private const string UnnumberedSeason = "Unnumbered seasons (negative keys) are identified by their position, which changes when seasons are added or renamed, so they cannot be referenced by season entries, anchors or overrides. Existing references keep working but cannot be changed.";

    private static void RequireNumbered(int? season)
    {
        if (season is < 0) { throw Invalid(UnnumberedSeason); }
    }

    private static void RequireRange(int? first, int? last)
    {
        if (!DocumentValidator.ValidRange(first, last))
        {
            throw Invalid($"An episode range needs numbers from 0 to {DocumentValidator.MaxEpisodeNumber}, and the first episode cannot come after the last.");
        }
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
            .Select(n => n is GroupNode g ? g with { Children = g.Children.Where(c => keep.Contains(c.SourceId)).Select(c => Unanchored(c, keep)).ToList() } : n is ItemNode i ? Unanchored(i, keep) : n);

    private static ItemNode Unanchored(ItemNode node, ISet<Guid> keep) => node.Anchor is { } a && !keep.Contains(a.SourceId) ? node with { Anchor = null } : node;

    /// <summary>The view without overrides of sections that no longer exist.</summary>
    /// <param name="view">View.</param>
    /// <returns>Pruned view.</returns>
    public static FranchiseView Pruned(FranchiseView view)
    {
        var all = view.All().ToList();
        var series = view.Nodes.OfType<SeriesNode>().Select(n => n.Id).ToHashSet();
        var nodes = all.Select(n => n.Id).ToHashSet();
        var shape = all.ToDictionary(n => n.Id);
        return view with
        {
            SectionOverrides = view.SectionOverrides.Where(o => nodes.Contains(o.Key.NodeId) && (o.Key.SeasonNumber is null || series.Contains(o.Key.NodeId))).ToList(),
            EntryOverrides = view.EntryOverrides.Where(o => shape.TryGetValue(o.Key.NodeId, out var n) && (n is ItemNode ? o.Key.Season is null : n is SeriesNode or SeasonNode && o.Key.Season is not null)).ToList()
        };
    }

    /// <summary>Removes sources that no node of any view refers to.</summary>
    /// <param name="doc">Document.</param>
    /// <returns>Document.</returns>
    public static FranchiseDocument WithoutUnusedSources(FranchiseDocument doc)
    {
        var nodes = doc.Views.SelectMany(v => v.All()).ToList();
        var used = nodes.Select(ViewNodes.SourceOf).Concat(nodes.Select(ViewNodes.AnchorSourceOf)).OfType<Guid>().ToHashSet();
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
            Id = request.ViewId is { } chosen && chosen != Guid.Empty ? chosen : Guid.NewGuid(),
            Name = request.Name!.Trim(),
            Presentation = request.Presentation ?? copy?.Presentation ?? Presentation.Grouped,
            Ordering = request.Ordering ?? copy?.Ordering ?? ViewOrdering.Manual,
            Nodes = copy is null ? [] : Clone(copy.Nodes, out var ids),
            SectionOverrides = []
        };
        if (copy is not null)
        {
            // Node IDs are new, so overrides are carried over through the old-to-new map.
            var map = Map(copy.Nodes, view.Nodes);
            view = view with
            {
                SectionOverrides = copy.SectionOverrides.Where(o => map.ContainsKey(o.Key.NodeId)).Select(o => o with { Key = o.Key with { NodeId = map[o.Key.NodeId] } }).ToList(),
                EntryOverrides = copy.EntryOverrides.Where(o => map.ContainsKey(o.Key.NodeId)).Select(o => o with { Key = o.Key with { NodeId = map[o.Key.NodeId] } }).ToList()
            };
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
        var hidden = request.Hidden ?? view.Hidden;
        if (hidden && !view.Hidden)
        {
            if (doc.Views[0].Id == viewId) { throw Invalid("The default order cannot be hidden. Make another order the default first."); }
            if (doc.Views.All(v => v.Id == viewId || v.Hidden)) { throw Invalid("At least one viewing order must stay visible."); }
        }

        return Replace(doc, view with { Name = request.Name?.Trim() ?? view.Name, Presentation = request.Presentation ?? view.Presentation, Ordering = request.Ordering ?? view.Ordering, Hidden = hidden });
    }

    /// <summary>Deletes a view. The last one cannot be deleted.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument DeleteView(FranchiseDocument doc, Guid viewId)
    {
        Find(doc, viewId);
        if (doc.Views.Count == 1) { throw Invalid("The last view cannot be deleted."); }
        var rest = doc.Views.Where(v => v.Id != viewId).ToList();
        if (rest.All(v => v.Hidden)) { throw Invalid("At least one viewing order must stay visible. Show another order before deleting this one."); }
        if (rest[0].Hidden) { var first = rest.First(v => !v.Hidden); rest = [first, .. rest.Where(v => v.Id != first.Id)]; } // deleting the default: the first visible order takes over
        return WithoutUnusedSources(doc with { Views = rest });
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
                node = new GroupNode { Id = request.NodeId ?? Guid.NewGuid(), Name = request.Name?.Trim() ?? string.Empty, Kind = request.GroupKind ?? GroupKind.Category, Children = [] };
                break;
            case "series":
                (doc, var seriesSource) = EnsureSource(doc, request.ItemId, MediaKind.Series, canSee);
                if (request.ParentGroupId is not null) { throw Invalid("Only items can be placed in a group."); }
                node = new SeriesNode { Id = request.NodeId ?? Guid.NewGuid(), SourceId = seriesSource };
                break;
            case "season":
                (doc, var seasonSource) = EnsureSource(doc, request.ItemId, MediaKind.Series, canSee);
                if (request.SeasonNumber is not { } number) { throw Invalid("A season number is required."); }
                RequireNumbered(number);
                if (request.ParentGroupId is not null) { throw Invalid("Only items can be placed in a group."); }
                RequireRange(request.FirstEpisode, request.LastEpisode);
                node = new SeasonNode { Id = request.NodeId ?? Guid.NewGuid(), SourceId = seasonSource, SeasonNumber = number, FirstEpisode = request.FirstEpisode, LastEpisode = request.LastEpisode };
                break;
            case "item":
                (doc, var itemSource) = EnsureSource(doc, request.ItemId, null, canSee);
                var kind = doc.Sources.First(s => s.Id == itemSource).Ref.Kind;
                if (kind == MediaKind.Series) { throw Invalid("A series is added with type \"series\" or \"season\"."); }
                EpisodeAnchor? anchor = null;
                if (request.AnchorSeriesItemId is not null || request.AnchorSeason is not null || request.AnchorEpisode is not null || request.AnchorPlacement is not null)
                {
                    // A partial anchor is refused, never ignored: the item would silently sit at its own place instead.
                    if (request.AnchorSeriesItemId is null || request.AnchorSeason is null || request.AnchorEpisode is null)
                    {
                        throw Invalid("An anchor needs a series (anchorSeriesItemId), a season (anchorSeason) and an episode (anchorEpisode); the placement is optional.");
                    }

                    RequireNumbered(request.AnchorSeason);
                    (doc, var anchorSource) = EnsureSource(doc, request.AnchorSeriesItemId, MediaKind.Series, canSee);
                    anchor = new EpisodeAnchor(anchorSource, request.AnchorSeason.Value, request.AnchorEpisode.Value, request.AnchorPlacement ?? AnchorPlacement.After);
                }

                node = new ItemNode { Id = request.NodeId ?? Guid.NewGuid(), SourceId = itemSource, Category = request.Category ?? (kind == MediaKind.Movie ? EntryCategory.Movie : EntryCategory.Other), Anchor = anchor };
                break;
            default:
                throw Invalid("Type must be series, season, item or group.");
        }

        if ((request.FirstEpisode is not null || request.LastEpisode is not null) && node is not SeasonNode)
        {
            throw Invalid("Only a season entry can be limited to a range of episodes.");
        }

        view = Find(doc, viewId);
        if (view.All().Any(n => n.GetType() == node.GetType() && Same(doc, n, node)))
        {
            throw Invalid(node is SeasonNode { IsRanged: true } ? "This season already has an entry with the same range of episodes in the view." : "This entry is already in the view.");
        }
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
            RequireNumbered(request.SeasonNumber);
            rest.Add(new SectionOverride { Key = key, DisplayName = name, DisplayNumber = request.DisplayNumber, Position = request.Position, Hidden = request.Hidden == true });
        }

        return Replace(doc, view with { SectionOverrides = rest });
    }

    /// <summary>Places an item node between the episodes of a series, or moves its anchor.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Item node.</param>
    /// <param name="request">Anchor.</param>
    /// <param name="canSee">Whether the caller may reference an item.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument SetAnchor(FranchiseDocument doc, Guid viewId, Guid nodeId, SetAnchorRequest request, Func<Guid, bool> canSee)
    {
        var view = Find(doc, viewId);
        var item = FindItem(view, nodeId);
        RequireNumbered(request.Season);
        (doc, var source) = EnsureSource(doc, request.SeriesItemId, MediaKind.Series, canSee);
        return WithItem(doc, viewId, item with { Anchor = new EpisodeAnchor(source, request.Season, request.Episode, request.Placement ?? AnchorPlacement.After) });
    }

    /// <summary>Removes an anchor, so the item sits at its own position in the view.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Item node.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument ClearAnchor(FranchiseDocument doc, Guid viewId, Guid nodeId)
        => WithoutUnusedSources(WithItem(doc, viewId, FindItem(Find(doc, viewId), nodeId) with { Anchor = null }));

    /// <summary>Sets, replaces or removes the sort date or hidden flag of one entry.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="request">Override.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument SetEntryOverride(FranchiseDocument doc, Guid viewId, SetEntryOverrideRequest request)
    {
        var view = Find(doc, viewId);
        var key = new EntryKey(request.NodeId, request.Season, request.Episode);
        var rest = view.EntryOverrides.Where(o => o.Key != key).ToList();
        if (request.Date is not null || request.Hidden == true)
        {
            RequireNumbered(request.Season);
            rest.Add(new EntryOverride { Key = key, Date = request.Date, Hidden = request.Hidden == true });
        }

        return Replace(doc, view with { EntryOverrides = rest });
    }

    /// <summary>
    /// Limits a season entry to a range of episodes, changes its range, or (with neither end) shows the whole season again. Overlapping ranges
    /// are allowed: an episode two entries hold appears once, in the first (D-034). Nothing in the library changes.
    /// </summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Season node.</param>
    /// <param name="request">Range.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument SetEpisodeRange(FranchiseDocument doc, Guid viewId, Guid nodeId, SetEpisodeRangeRequest request)
    {
        var view = Find(doc, viewId);
        var node = view.All().FirstOrDefault(n => n.Id == nodeId) ?? throw new FranchiseException(FranchiseError.NotFound, "Node not found.");
        if (node is not SeasonNode season) { throw Invalid("Only a season entry can be limited to a range of episodes. Add the season on its own first."); }
        RequireNumbered(season.SeasonNumber);
        RequireRange(request.FirstEpisode, request.LastEpisode);
        var changed = season with { FirstEpisode = request.FirstEpisode, LastEpisode = request.LastEpisode };
        if (view.All().OfType<SeasonNode>().Any(n => n.Id != nodeId && Same(doc, n, changed)))
        {
            throw Invalid("Another entry of this season already shows the same range of episodes.");
        }

        return Replace(doc, view with { Nodes = view.Nodes.Select(n => n.Id == nodeId ? changed : n).ToList() });
    }

    /// <summary>Changes the label of an item entry, or the name and kind of a group. What is not given stays.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Node.</param>
    /// <param name="request">Changes.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument UpdateNode(FranchiseDocument doc, Guid viewId, Guid nodeId, UpdateNodeRequest request)
    {
        var view = Find(doc, viewId);
        var node = view.All().FirstOrDefault(n => n.Id == nodeId) ?? throw new FranchiseException(FranchiseError.NotFound, "Node not found.");
        ViewNode changed;
        switch (node)
        {
            case ItemNode item:
                if (request.Name is not null || request.GroupKind is not null) { throw Invalid("An item entry has a label, not a name or a kind."); }
                changed = request.Category is { } category ? item with { Category = category } : item;
                break;
            case GroupNode group:
                if (request.Category is not null) { throw Invalid("A group has a name and a kind, not a label."); }
                if (request.Name is not null && !DocumentValidator.ValidName(request.Name)) { throw Invalid($"A group name of 1 to {DocumentValidator.MaxNameLength} characters is required."); }
                changed = group with { Name = request.Name?.Trim() ?? group.Name, Kind = request.GroupKind ?? group.Kind };
                break;
            default:
                throw Invalid("Only item entries and groups can be edited this way.");
        }

        var nodes = view.Nodes.Select(n => n.Id == nodeId ? changed : n is GroupNode g ? g with { Children = g.Children.Select(c => c.Id == nodeId && changed is ItemNode i ? i : c).ToList() } : n).ToList();
        return Replace(doc, view with { Nodes = nodes });
    }

    /// <summary>Makes a view the franchise's default: the one users see first. The default is the first view; nothing else about the document changes.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="viewId">View.</param>
    /// <returns>Document.</returns>
    public FranchiseDocument SetDefaultView(FranchiseDocument doc, Guid viewId)
    {
        var view = Find(doc, viewId);
        if (view.Hidden) { throw Invalid("A hidden order cannot be the default. Show it first."); }
        return doc.Views[0].Id == viewId ? doc : doc with { Views = [view, .. doc.Views.Where(v => v.Id != viewId)] };
    }

    private static ItemNode FindItem(FranchiseView view, Guid nodeId)
        => view.All().FirstOrDefault(n => n.Id == nodeId) is ItemNode item ? item : throw new FranchiseException(FranchiseError.NotFound, "Item entry not found.");

    private static FranchiseDocument WithItem(FranchiseDocument doc, Guid viewId, ItemNode item)
    {
        var view = Find(doc, viewId);
        var nodes = view.Nodes.Select(n => n is GroupNode g ? g with { Children = g.Children.Select(c => c.Id == item.Id ? item : c).ToList() } : n.Id == item.Id ? item : n).ToList();
        return Replace(doc, view with { Nodes = nodes });
    }

    private static FranchiseView Find(FranchiseDocument doc, Guid viewId)
        => doc.Views.FirstOrDefault(v => v.Id == viewId) ?? throw new FranchiseException(FranchiseError.NotFound, "View not found.");

    private static FranchiseDocument Replace(FranchiseDocument doc, FranchiseView view)
        => doc with { Views = doc.Views.Select(v => v.Id == view.Id ? view : v).ToList() };

    // Two entries are the same when they show the same item (resolved identity), not merely the same source record.
    private bool Same(FranchiseDocument doc, ViewNode a, ViewNode b) => (a, b) switch
    {
        (SeriesNode x, SeriesNode y) => SameItem(doc, x.SourceId, y.SourceId),
        (SeasonNode x, SeasonNode y) => x.SeasonNumber == y.SeasonNumber && x.FirstEpisode == y.FirstEpisode && x.LastEpisode == y.LastEpisode && SameItem(doc, x.SourceId, y.SourceId),
        (ItemNode x, ItemNode y) => SameItem(doc, x.SourceId, y.SourceId),
        _ => false
    };

    private bool SameItem(FranchiseDocument doc, Guid first, Guid second)
    {
        if (first == second) { return true; }
        var a = doc.Sources.FirstOrDefault(s => s.Id == first);
        var b = doc.Sources.FirstOrDefault(s => s.Id == second);
        return a is not null && b is not null && ItemOf(a) is { } item && item == ItemOf(b);
    }

    private Guid? ItemOf(FranchiseSource source) => _resolver?.Resolve(source.Ref).Item?.Id;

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

        // By resolved identity first: a source whose stored ID went stale after a rename still counts as this item.
        if (doc.Sources.FirstOrDefault(s => s.Ref.Kind == item.Kind && (ItemOf(s) == id || (s.Ref.LastItemId == id && ItemOf(s) is null))) is { } existing)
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
