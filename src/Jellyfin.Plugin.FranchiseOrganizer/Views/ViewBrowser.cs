using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.FranchiseOrganizer.Views;

/// <summary>What a section is.</summary>
public enum SectionKind
{
    /// <summary>All of a series (grouped presentation).</summary>
    Series,

    /// <summary>One season of a series.</summary>
    Season,

    /// <summary>One movie or episode.</summary>
    Item,

    /// <summary>A named group of items.</summary>
    Group
}

/// <summary>A view as listed to a user.</summary>
/// <param name="Id">View.</param>
/// <param name="Name">Name.</param>
/// <param name="Presentation">Default presentation.</param>
public record ViewSummary(Guid Id, string Name, Presentation Presentation);

/// <summary>One entry of a franchise view. Names, artwork and numbers come from Jellyfin unless overridden.</summary>
/// <param name="NodeId">Node.</param>
/// <param name="SeasonNumber">Season of a series node in flat presentation.</param>
/// <param name="Kind">Kind.</param>
/// <param name="Name">Name shown: the override, else Jellyfin's.</param>
/// <param name="NativeName">Jellyfin's name, if the section has an item.</param>
/// <param name="Number">Number shown: the override, else Jellyfin's season number.</param>
/// <param name="Position">Sort position applied.</param>
/// <param name="Category">Label of an item entry.</param>
/// <param name="GroupKind">Kind of a group.</param>
/// <param name="ItemCount">Items in a group.</param>
/// <param name="Item">The Jellyfin item (season, series, movie or episode) with the user's data.</param>
public record SectionDto(Guid NodeId, int? SeasonNumber, SectionKind Kind, string? Name, string? NativeName, int? Number, double Position,
    EntryCategory? Category, GroupKind? GroupKind, int? ItemCount, BaseItemDto? Item);

/// <summary>One entry of the timeline.</summary>
/// <param name="Index">Position in the whole timeline.</param>
/// <param name="NodeId">Owning node.</param>
/// <param name="SeasonNumber">Season key of the section it belongs to.</param>
/// <param name="Episode">Episode number, or the anchor's for an anchored item.</param>
/// <param name="Kind">Episode or standalone item.</param>
/// <param name="Category">Label of an item entry.</param>
/// <param name="Date">Sort date used.</param>
/// <param name="DateSource">Where it came from.</param>
/// <param name="Item">The Jellyfin item with the user's data.</param>
public record TimelineEntryDto(int Index, Guid NodeId, int? SeasonNumber, int? Episode, EntryKind Kind, EntryCategory? Category, DateTime? Date, DateSource DateSource, BaseItemDto? Item);

/// <summary>
/// Turns a franchise view into an ordered list of sections for one user, in grouped or flat presentation,
/// and lists what is in a section. Hierarchy of the library is not used for placement; only visibility is.
/// </summary>
public sealed class ViewBrowser
{
    private const int SeasonPage = 200;
    private readonly TimelineEngine _engine = new();

    private readonly FranchiseStore _store;
    private readonly ReferenceResolver _resolver;
    private readonly IUserLibrary _library;

    /// <summary>Initializes a new instance of the <see cref="ViewBrowser"/> class.</summary>
    /// <param name="store">Store.</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="library">User-scoped library.</param>
    public ViewBrowser(FranchiseStore store, ReferenceResolver resolver, IUserLibrary library)
    {
        _store = store;
        _resolver = resolver;
        _library = library;
    }

    /// <summary>Lists the views of a franchise.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <returns>Views.</returns>
    public async Task<IReadOnlyList<ViewSummary>> ViewsAsync(Guid user, Guid franchiseId)
        => (await LoadAsync(user, franchiseId).ConfigureAwait(false)).Views.Select(v => new ViewSummary(v.Id, v.Name, v.Presentation)).ToList();

    /// <summary>Lists the sections of a view.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="flat">Presentation; null for the view's default.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>A page of sections.</returns>
    public async Task<Page<SectionDto>> SectionsAsync(Guid user, Guid franchiseId, Guid viewId, bool? flat, int startIndex, int limit)
    {
        var doc = await LoadAsync(user, franchiseId).ConfigureAwait(false);
        var view = doc.Views.FirstOrDefault(v => v.Id == viewId) ?? throw NotFound();
        var all = Build(user, doc, view, flat ?? view.Presentation == Presentation.Flat);
        return new Page<SectionDto>(all.Skip(startIndex).Take(limit).ToList(), all.Count, startIndex);
    }

    /// <summary>Lists what a section holds: episodes of a season, the seasons of a series, an item, or a group's items.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="nodeId">Node.</param>
    /// <param name="seasonNumber">Season of a series node.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>The page.</returns>
    public async Task<QueryResult<BaseItemDto>> ItemsAsync(Guid user, Guid franchiseId, Guid viewId, Guid nodeId, int? seasonNumber, int startIndex, int limit)
    {
        var doc = await LoadAsync(user, franchiseId).ConfigureAwait(false);
        var view = doc.Views.FirstOrDefault(v => v.Id == viewId) ?? throw NotFound();
        var node = view.All().FirstOrDefault(n => n.Id == nodeId) ?? throw NotFound();
        if (view.SectionOverrides.Any(o => o.Key == new SectionKey(nodeId, seasonNumber) && o.Hidden)) { throw NotFound(); }

        switch (node)
        {
            case SeriesNode series when seasonNumber is null:
                return _library.Seasons(user, Visible(user, doc, series.SourceId) ?? throw NotFound(), startIndex, limit) ?? throw NotFound();
            case SeriesNode series:
                return Anchored(user, doc, view, series.Id, seasonNumber.Value, startIndex, limit)
                    ?? Episodes(user, doc, series.SourceId, seasonNumber.Value, startIndex, limit);
            case SeasonNode season:
                return Anchored(user, doc, view, season.Id, season.SeasonNumber, startIndex, limit)
                    ?? Episodes(user, doc, season.SourceId, season.SeasonNumber, startIndex, limit);
            case ItemNode item:
                var one = Visible(user, doc, item.SourceId) ?? throw NotFound();
                return new QueryResult<BaseItemDto>(startIndex, 1, startIndex == 0 ? _library.Describe(user, [one]) : []);
            case GroupNode group:
                var ids = group.Children.Select(c => Visible(user, doc, c.SourceId)).OfType<Guid>().ToList();
                if (ids.Count == 0) { throw NotFound(); }
                return new QueryResult<BaseItemDto>(startIndex, ids.Count, _library.Describe(user, ids.Skip(startIndex).Take(limit).ToList()));
            default:
                throw NotFound();
        }
    }

    /// <summary>
    /// Lists the entries of a view as one stream of playable items in manual or chronological order (D-033).
    /// Only the requested page is turned into Jellyfin items; ordering uses a light per-series index.
    /// </summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="order">Order; the view's default if null.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>A page of entries.</returns>
    public async Task<Page<TimelineEntryDto>> TimelineAsync(Guid user, Guid franchiseId, Guid viewId, TimelineOrder? order, int startIndex, int limit)
    {
        var (doc, view, entries) = await EntriesAsync(user, franchiseId, viewId, order).ConfigureAwait(false);
        return new Page<TimelineEntryDto>(Dtos(user, doc, view, entries, startIndex, limit), entries.Count, startIndex);
    }

    /// <summary>The first entry the user has not played, in timeline order.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="order">Order; the view's default if null.</param>
    /// <returns>The entry, or null when everything is played.</returns>
    public async Task<TimelineEntryDto?> NextAsync(Guid user, Guid franchiseId, Guid viewId, TimelineOrder? order)
    {
        var (doc, view, entries) = await EntriesAsync(user, franchiseId, viewId, order).ConfigureAwait(false);
        for (var start = 0; start < entries.Count; start += 100)
        {
            if (Dtos(user, doc, view, entries, start, 100).FirstOrDefault(d => d.Item?.UserData?.Played != true) is { } next) { return next; }
        }

        return null;
    }

    private async Task<(FranchiseDocument Doc, FranchiseView View, IReadOnlyList<TimelineEntry> Entries)> EntriesAsync(Guid user, Guid franchiseId, Guid viewId, TimelineOrder? order)
    {
        var doc = await LoadAsync(user, franchiseId).ConfigureAwait(false);
        var view = doc.Views.FirstOrDefault(v => v.Id == viewId) ?? throw NotFound();
        return (doc, view, _engine.Build(view, order ?? (view.Ordering == ViewOrdering.Chronological ? TimelineOrder.Chronological : TimelineOrder.Manual), Source(user, doc, view)));
    }

    private List<TimelineEntryDto> Dtos(Guid user, FranchiseDocument doc, FranchiseView view, IReadOnlyList<TimelineEntry> entries, int startIndex, int limit)
    {
        _ = doc;
        var page = entries.Skip(startIndex).Take(limit).ToList();
        var items = _library.Describe(user, page.Select(e => e.ItemId).ToList()).ToDictionary(d => d.Id);
        var categories = view.All().OfType<ItemNode>().ToDictionary(n => n.Id, n => n.Category);
        return page.Select((e, i) => new TimelineEntryDto(startIndex + i, e.NodeId, e.SeasonKey, e.Episode, e.Kind,
            e.Kind == EntryKind.Item && categories.TryGetValue(e.NodeId, out var c) ? c : null, e.Date, e.Source, items.GetValueOrDefault(e.ItemId))).ToList();
    }

    private LibrarySource Source(Guid user, FranchiseDocument doc, FranchiseView view)
    {
        var itemIds = view.All().OfType<ItemNode>().Select(n => Visible(user, doc, n.SourceId)).OfType<Guid>().Distinct().ToList();
        var dates = _library.Describe(user, itemIds).ToDictionary(d => d.Id, d => d.PremiereDate);
        return new LibrarySource(this, user, doc, dates);
    }

    private sealed class LibrarySource : ITimelineSource
    {
        private readonly ViewBrowser _owner;
        private readonly Guid _user;
        private readonly FranchiseDocument _doc;
        private readonly Dictionary<Guid, DateTime?> _dates;

        public LibrarySource(ViewBrowser owner, Guid user, FranchiseDocument doc, Dictionary<Guid, DateTime?> dates)
        {
            _owner = owner;
            _user = user;
            _doc = doc;
            _dates = dates;
        }

        public Guid? VisibleItem(Guid sourceId) => _owner.Visible(_user, _doc, sourceId);

        public IReadOnlyList<SeasonInfo> Seasons(Guid seriesItem) => _owner.Seasons(_user, seriesItem).Select(s => new SeasonInfo(s.Id, s.IndexNumber)).ToList();

        public IReadOnlyList<EpisodeKey> Episodes(Guid seriesItem) => _owner._library.EpisodeIndex(_user, seriesItem);

        public DateTime? DateOf(Guid itemId) => _dates.GetValueOrDefault(itemId);
    }

    private static FranchiseException NotFound() => new(FranchiseError.NotFound, "Not found.");

    // The same answer for "absent" and "nothing visible".
    private async Task<FranchiseDocument> LoadAsync(Guid user, Guid franchiseId)
    {
        var doc = (await _store.GetAsync(franchiseId).ConfigureAwait(false))?.Document ?? throw NotFound();
        return doc.Sources.Any(s => Visible(user, doc, s.Id) is not null) ? doc : throw NotFound();
    }

    private Guid? Visible(Guid user, FranchiseDocument doc, Guid sourceId)
        => doc.Sources.FirstOrDefault(s => s.Id == sourceId) is { } source && _resolver.Resolve(source.Ref).Item is { } item && _library.CanSee(user, item.Id) ? item.Id : null;

    // Every season: pages are read until the reported total is reached, so nothing is cut off.
    // A season that has anchored items listed among its episodes is built in memory (one season is small).
    private QueryResult<BaseItemDto>? Anchored(Guid user, FranchiseDocument doc, FranchiseView view, Guid nodeId, int seasonKey, int startIndex, int limit)
    {
        var anchored = view.All().OfType<ItemNode>().Any(n => n.Anchor is { } a && a.Season == seasonKey && TimelineEngine.Host(view, n, a) is { } h && h.Node.Id == nodeId);
        if (!anchored) { return null; }
        var entries = _engine.Build(view, TimelineOrder.Manual, Source(user, doc, view)).Where(e => e.SectionNodeId == nodeId && e.SeasonKey == seasonKey).ToList();
        return new QueryResult<BaseItemDto>(startIndex, entries.Count, _library.Describe(user, entries.Skip(startIndex).Take(limit).Select(e => e.ItemId).ToList()));
    }

    private IReadOnlyList<BaseItemDto> Seasons(Guid user, Guid seriesItem)
    {
        var all = new List<BaseItemDto>();
        while (true)
        {
            var page = _library.Seasons(user, seriesItem, all.Count, SeasonPage);
            if (page is null || page.Items.Count == 0) { break; }
            all.AddRange(page.Items);
            if (all.Count >= page.TotalRecordCount) { break; }
        }

        return all;
    }

    // Season keys: the number, or -1, -2, ... for unnumbered seasons in Jellyfin's order.
    private static List<(int Key, BaseItemDto Season)> Keyed(IReadOnlyList<BaseItemDto> seasons)
    {
        var keys = TimelineEngine.SeasonKeys(seasons.Select(x => new SeasonInfo(x.Id, x.IndexNumber)).ToList());
        return seasons.Select(x => (keys[x.Id], x)).ToList();
    }

    private QueryResult<BaseItemDto> Episodes(Guid user, FranchiseDocument doc, Guid sourceId, int number, int startIndex, int limit)
    {
        var series = Visible(user, doc, sourceId) ?? throw NotFound();
        var season = Keyed(Seasons(user, series)).FirstOrDefault(s => s.Key == number).Season ?? throw NotFound();
        return _library.Episodes(user, series, season.Id, startIndex, limit) ?? throw NotFound();
    }

    // Order: sort position, then the node's place in the view, then the season number.
    private List<SectionDto> Build(Guid user, FranchiseDocument doc, FranchiseView view, bool flat)
    {
        var found = new List<(SectionDto Section, decimal Rank, int Order, decimal Season)>();
        for (var i = 0; i < view.Nodes.Count; i++)
        {
            switch (view.Nodes[i])
            {
                case SeriesNode series when Visible(user, doc, series.SourceId) is { } seriesItem:
                    if (flat)
                    {
                        foreach (var (key, season) in Keyed(Seasons(user, seriesItem)))
                        {
                            Add(found, view, i, series.Id, key, SectionKind.Season, season, null, null, null, i + TimelineEngine.Offset(key));
                        }
                    }
                    else
                    {
                        Add(found, view, i, series.Id, null, SectionKind.Series, _library.Describe(user, [seriesItem]).FirstOrDefault(), null, null, null, i);
                    }

                    break;
                case SeasonNode season when Visible(user, doc, season.SourceId) is { } seriesItem
                    && Keyed(Seasons(user, seriesItem)).FirstOrDefault(s => s.Key == season.SeasonNumber).Season is { } native:
                    Add(found, view, i, season.Id, null, SectionKind.Season, native, null, null, null, i);
                    break;
                case ItemNode item when item.Anchor is { } anchor && TimelineEngine.Host(view, item, anchor) is not null:
                    break; // Sits among the episodes of its anchor's section.
                case ItemNode item when Visible(user, doc, item.SourceId) is { } itemId:
                    Add(found, view, i, item.Id, null, SectionKind.Item, _library.Describe(user, [itemId]).FirstOrDefault(), item.Category, null, null, i);
                    break;
                case GroupNode group:
                    var count = group.Children.Count(c => Visible(user, doc, c.SourceId) is not null);
                    if (count > 0)
                    {
                        Add(found, view, i, group.Id, null, SectionKind.Group, null, null, group.Kind, count, i, group.Name);
                    }

                    break;
            }
        }

        return found.OrderBy(f => f.Rank).ThenBy(f => f.Order).ThenBy(f => f.Season).Select(f => f.Section).ToList();
    }

    private static void Add(List<(SectionDto, decimal, int, decimal)> found, FranchiseView view, int order, Guid nodeId, int? season, SectionKind kind,
        BaseItemDto? native, EntryCategory? category, GroupKind? groupKind, int? count, decimal rank, string? groupName = null)
    {
        var key = new SectionKey(nodeId, kind == SectionKind.Season && view.Nodes[order] is SeriesNode ? season : null);
        var over = view.SectionOverrides.FirstOrDefault(o => o.Key == key);
        if (over?.Hidden == true) { return; }

        var position = over?.Position is { } p ? (decimal)p : rank;
        found.Add((
            new SectionDto(nodeId, key.SeasonNumber, kind, over?.DisplayName ?? native?.Name ?? groupName, native?.Name ?? groupName,
                over?.DisplayNumber ?? native?.IndexNumber, (double)position, category, groupKind, count, native),
            position, order, TimelineEngine.Offset(season ?? 0)));
    }
}
