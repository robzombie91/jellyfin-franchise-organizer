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
/// <param name="IsDefault">Whether this is the franchise's default viewing order (the first).</param>
public record ViewSummary(Guid Id, string Name, Presentation Presentation, bool IsDefault = false);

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
/// <param name="ItemCount">Items in a group; for a season section of the flat presentation, the entries the user can see in it (episodes, plus anchored items).</param>
/// <param name="Item">The Jellyfin item (season, series, movie or episode) with the user's data.</param>
/// <param name="EpisodeCount">For a season section of the flat presentation: the episodes among its <paramref name="ItemCount"/> entries (the rest are anchored items).</param>
public record SectionDto(Guid NodeId, int? SeasonNumber, SectionKind Kind, string? Name, string? NativeName, int? Number, double Position,
    EntryCategory? Category, GroupKind? GroupKind, int? ItemCount, BaseItemDto? Item, int? EpisodeCount = null);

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
/// <param name="Revision">Set by the Next call only: the revision <paramref name="Index"/> belongs to, comparable with the revision of a page (D-034).</param>
/// <param name="SectionNodeId">The node whose section lists the entry: its own node, the host of an anchor, or the group it is in. Unambiguous where season numbers repeat across series.</param>
/// <param name="SectionIndex">Set by the Next call only, for manual order: the entry's position in its section's item list, so a client can load the right page directly.</param>
public record TimelineEntryDto(int Index, Guid NodeId, int? SeasonNumber, int? Episode, EntryKind Kind, EntryCategory? Category, DateTime? Date, DateSource DateSource, BaseItemDto? Item, string? Revision = null,
    Guid? SectionNodeId = null, int? SectionIndex = null);

/// <summary>One entry of a timeline outline: enough to search and jump, without user data or artwork.</summary>
/// <param name="Index">Position in the user's timeline (the same index as a timeline page).</param>
/// <param name="ItemId">Original Jellyfin item.</param>
/// <param name="Name">Item name.</param>
/// <param name="Series">Series of an episode.</param>
/// <param name="Season">Season number of an episode (negative for an unnumbered season).</param>
/// <param name="Episode">Episode number.</param>
/// <param name="Kind">Episode, or the entry's category (Movie, Special, ...) or item kind.</param>
/// <param name="Section">The label of the section that lists it (custom display names included).</param>
/// <param name="SectionNodeId">The node of that section: tells apart equal season numbers of different series.</param>
public record OutlineEntry(int Index, Guid ItemId, string Name, string? Series, int? Season, int? Episode, string Kind, string? Section, Guid SectionNodeId);

/// <summary>The whole timeline of one view and order as one user sees it, in order (Phase 9.4.1B navigation).</summary>
/// <param name="Entries">Entries.</param>
/// <param name="Total">Entry count (equals a timeline page's TotalRecordCount).</param>
/// <param name="Revision">The revision the indexes belong to (D-034).</param>
public record TimelineOutline(IReadOnlyList<OutlineEntry> Entries, int Total, string Revision);

/// <summary>
/// Turns a franchise view into an ordered list of sections for one user, in grouped or flat presentation,
/// and lists what is in a section. Hierarchy of the library is not used for placement; only visibility is.
/// </summary>
public sealed class ViewBrowser
{
    private const int SeasonPage = 200;
    private readonly TimelineEngine _engine = new();

    // Phase 9.4.1B: the user's visible timeline of a STORED view, reused by pages, flat section counts, the outline and Next Up. The key holds everything the list
    // depends on: user, franchise, document revision, view, order and the library's index revision for that user (item changes and the user's access settings).
    // Bounded (MaxCachedTimelines; the oldest goes first) and short-lived (CachedTimelineAge), so a missed library event never serves a stale list for long.
    // Drafts never use it (their document is not stored under its revision). Entries carry no playback state.
    private const int MaxCachedTimelines = 32;
    private static readonly TimeSpan CachedTimelineAge = TimeSpan.FromMinutes(5);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, IReadOnlyList<TimelineEntry> Entries)> _timelines = new();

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
    /// <param name="includeHidden">True to include orders an administrator hid from users (default false).</param>
    public async Task<IReadOnlyList<ViewSummary>> ViewsAsync(Guid user, Guid franchiseId, bool includeHidden = false)
        => (await LoadAsync(user, franchiseId).ConfigureAwait(false)).Views.Select((v, i) => (v, i)).Where(x => includeHidden || !x.v.Hidden).Select(x => new ViewSummary(x.v.Id, x.v.Name, x.v.Presentation, x.i == 0)).ToList();

    /// <summary>Lists the sections of a view.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="flat">Presentation; null for the view's default.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="ifRevision">The revision of the pages read so far; a different current revision answers 412 (D-034).</param>
    /// <returns>A page of sections.</returns>
    public async Task<Page<SectionDto>> SectionsAsync(Guid user, Guid franchiseId, Guid viewId, bool? flat, int startIndex, int limit, string? ifRevision = null)
    {
        var doc = await LoadAsync(user, franchiseId).ConfigureAwait(false);
        var view = doc.Views.FirstOrDefault(v => v.Id == viewId) ?? throw NotFound();
        var revision = CheckedRevision(user, doc, ifRevision);
        var all = Build(user, doc, view, flat ?? view.Presentation == Presentation.Flat);
        return new Page<SectionDto>(all.Skip(startIndex).Take(limit).ToList(), all.Count, startIndex, revision);
    }

    /// <summary>
    /// The revision of what a user's pages are built from: the franchise document's revision and the state of the
    /// library index (item changes and the user's access). It changes whenever a page could shift (D-034).
    /// </summary>
    /// <param name="user">User.</param>
    /// <param name="doc">Document.</param>
    /// <returns>An opaque string.</returns>
    public string RevisionOf(Guid user, FranchiseDocument doc) => $"d{doc.Revision}.{_library.IndexRevision(user)}";

    // Read before the page is built, so a change during the build shows up as stale on the next request.
    private string CheckedRevision(Guid user, FranchiseDocument doc, string? ifRevision)
    {
        var revision = RevisionOf(user, doc);
        return ifRevision is null || string.Equals(ifRevision, revision, StringComparison.Ordinal)
            ? revision
            : throw new FranchiseException(FranchiseError.PreconditionFailed, "The franchise or library changed since the first page was read. Start again from the first page.");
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
        var ctx = new ViewContext(view, Source(user, doc, view));
        if (ctx.IsHidden(nodeId, seasonNumber)) { throw NotFound(); }

        switch (node)
        {
            case SeriesNode series when seasonNumber is null:
                return _library.Seasons(user, Visible(user, doc, series.SourceId) ?? throw NotFound(), startIndex, limit) ?? throw NotFound();
            case SeriesNode series:
                return Curated(user, ctx, series.Id, seasonNumber.Value, startIndex, limit)
                    ?? Episodes(user, doc, series.SourceId, seasonNumber.Value, startIndex, limit);
            case SeasonNode season:
                // A range of episodes is always listed from the engine, so the section holds exactly the episodes the timeline gives it.
                return Curated(user, ctx, season.Id, season.SeasonNumber, startIndex, limit, season.IsRanged)
                    ?? Episodes(user, doc, season.SourceId, season.SeasonNumber, startIndex, limit);
            case ItemNode item when !ctx.IsDuplicate(item):
                var one = Visible(user, doc, item.SourceId) ?? throw NotFound();
                return new QueryResult<BaseItemDto>(startIndex, 1, startIndex == 0 ? _library.Describe(user, [one]) : []);
            case GroupNode group:
                var ids = group.Children.Where(c => !ctx.IsHidden(c.Id, null) && !ctx.IsDuplicate(c)).Select(c => Visible(user, doc, c.SourceId)).OfType<Guid>().ToList();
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
    /// <param name="ifRevision">The revision of the pages read so far; a different current revision answers 412 (D-034).</param>
    /// <returns>A page of entries.</returns>
    public async Task<Page<TimelineEntryDto>> TimelineAsync(Guid user, Guid franchiseId, Guid viewId, TimelineOrder? order, int startIndex, int limit, string? ifRevision = null)
    {
        var (doc, view, entries, revision) = await EntriesAsync(user, franchiseId, viewId, order, ifRevision).ConfigureAwait(false);
        // Entries are already limited to what the user can see, so Index and TotalRecordCount are the user's own.
        return new Page<TimelineEntryDto>(Dtos(user, doc, view, entries, startIndex, limit).Where(d => d.Item is not null).ToList(), entries.Count, startIndex, revision);
    }

    /// <summary>
    /// The whole timeline as a compact outline for search and jump: the same entries, order, indexes and visibility as the timeline pages (built by the same engine, filtered
    /// to what the user can see before anything is numbered). Names only: no user data, no artwork. Nothing is written.
    /// </summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="order">Order; the view's default if null.</param>
    /// <returns>The outline.</returns>
    public async Task<TimelineOutline> OutlineAsync(Guid user, Guid franchiseId, Guid viewId, TimelineOrder? order)
    {
        var (doc, view, entries, revision) = await EntriesAsync(user, franchiseId, viewId, order, null).ConfigureAwait(false);
        var labels = _library.Labels(user, entries.Select(e => e.ItemId).Distinct().ToList());
        var sections = new Dictionary<(Guid, int?), string?>();
        foreach (var s in Build(user, doc, view, true)) { sections.TryAdd((s.NodeId, s.SeasonNumber), s.Name); }
        var categories = view.All().OfType<ItemNode>().ToDictionary(n => n.Id, n => n.Category);
        string? SectionOf(TimelineEntry e) => sections.GetValueOrDefault((e.SectionNodeId, e.SeasonKey)) ?? sections.GetValueOrDefault((e.SectionNodeId, null)) ?? sections.GetValueOrDefault((e.NodeId, null));
        var list = entries.Select((e, i) =>
        {
            var label = labels.GetValueOrDefault(e.ItemId);
            var kind = e.Kind == EntryKind.Episode ? "Episode" : categories.TryGetValue(e.NodeId, out var c) ? c.ToString() : label?.Type ?? "Item";
            return new OutlineEntry(i, e.ItemId, label?.Name ?? string.Empty, label?.SeriesName, e.Kind == EntryKind.Episode ? e.SeasonKey : null, e.Kind == EntryKind.Episode ? e.Episode : null, kind, SectionOf(e), e.SectionNodeId);
        }).ToList();
        return new TimelineOutline(list, list.Count, revision);
    }

    /// <summary>The first entry the user has not played, in timeline order.</summary>
    /// <param name="user">User.</param>
    /// <param name="franchiseId">Franchise.</param>
    /// <param name="viewId">View.</param>
    /// <param name="order">Order; the view's default if null.</param>
    /// <returns>The entry, or null when everything is played.</returns>
    public async Task<TimelineEntryDto?> NextAsync(Guid user, Guid franchiseId, Guid viewId, TimelineOrder? order)
    {
        var (doc, view, entries, revision) = await EntriesAsync(user, franchiseId, viewId, order, null).ConfigureAwait(false);
        var manual = (order ?? (view.Ordering == ViewOrdering.Chronological ? TimelineOrder.Chronological : TimelineOrder.Manual)) == TimelineOrder.Manual;
        for (var start = 0; start < entries.Count; start += 100)
        {
            if (Dtos(user, doc, view, entries, start, 100).FirstOrDefault(d => d.Item is { } item && item.UserData?.Played != true) is { } next)
            {
                // Where the entry sits in its section's list (manual order only: sections list items in the view's own order).
                var entry = entries[next.Index];
                int? at = manual && (entry.Kind == EntryKind.Episode || entry.SectionNodeId != entry.NodeId)
                    ? entries.Take(next.Index).Count(e => e.SectionNodeId == entry.SectionNodeId && e.SeasonKey == entry.SeasonKey)
                    : null;
                return next with { Revision = revision, SectionIndex = at };
            }
        }

        return null;
    }

    private async Task<(FranchiseDocument Doc, FranchiseView View, IReadOnlyList<TimelineEntry> Entries, string Revision)> EntriesAsync(Guid user, Guid franchiseId, Guid viewId, TimelineOrder? order, string? ifRevision)
    {
        var doc = await LoadAsync(user, franchiseId).ConfigureAwait(false);
        var view = doc.Views.FirstOrDefault(v => v.Id == viewId) ?? throw NotFound();
        var revision = CheckedRevision(user, doc, ifRevision);
        var chosen = order ?? (view.Ordering == ViewOrdering.Chronological ? TimelineOrder.Chronological : TimelineOrder.Manual);
        // Only entries the user can see now: Index and TotalRecordCount describe what they can reach (a cached episode index can lag a permission change).
        return (doc, view, StoredEntries(user, doc, view, chosen), revision);
    }

    /// <summary>Gets how many visible timelines are cached now (tests).</summary>
    public int CachedTimelines => _timelines.Count;

    // A stored view's visible timeline, from the cache when nothing it depends on has changed.
    private IReadOnlyList<TimelineEntry> StoredEntries(Guid user, FranchiseDocument doc, FranchiseView view, TimelineOrder order)
    {
        var key = string.Join('|', user.ToString("N"), doc.Id.ToString("N"), doc.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), view.Id.ToString("N"), order, _library.IndexRevision(user));
        var now = DateTime.UtcNow;
        if (_timelines.TryGetValue(key, out var hit) && now - hit.At < CachedTimelineAge) { return hit.Entries; }
        var built = VisibleEntries(user, new ViewContext(view, Source(user, doc, view)), order);
        foreach (var old in _timelines.Where(x => now - x.Value.At >= CachedTimelineAge).Select(x => x.Key).ToList()) { _timelines.TryRemove(old, out _); }
        while (_timelines.Count >= MaxCachedTimelines && _timelines.OrderBy(x => x.Value.At).Select(x => x.Key).FirstOrDefault() is { } oldest) { _timelines.TryRemove(oldest, out _); }
        _timelines[key] = (now, built);
        return built;
    }

    // The timeline's entries limited to what the user can see now. Every listing that pages must filter BEFORE it pages, or a page shortens and the next one repeats or skips entries.
    private IReadOnlyList<TimelineEntry> VisibleEntries(Guid user, ViewContext ctx, TimelineOrder order)
    {
        var built = _engine.Build(ctx, order);
        var visible = _library.VisibleIds(user, built.Select(e => e.ItemId));
        return built.Where(e => visible.Contains(e.ItemId)).ToList();
    }

    private List<TimelineEntryDto> Dtos(Guid user, FranchiseDocument doc, FranchiseView view, IReadOnlyList<TimelineEntry> entries, int startIndex, int limit)
    {
        _ = doc;
        var page = entries.Skip(startIndex).Take(limit).ToList();
        var items = _library.Describe(user, page.Select(e => e.ItemId).ToList()).ToDictionary(d => d.Id);
        var categories = view.All().OfType<ItemNode>().ToDictionary(n => n.Id, n => n.Category);
        return page.Select((e, i) => new TimelineEntryDto(startIndex + i, e.NodeId, e.SeasonKey, e.Episode, e.Kind,
            e.Kind == EntryKind.Item && categories.TryGetValue(e.NodeId, out var c) ? c : null, e.Date, e.Source, items.GetValueOrDefault(e.ItemId), null, e.SectionNodeId)).ToList();
    }

    private LibrarySource Source(Guid user, FranchiseDocument doc, FranchiseView view)
    {
        // Dates are only needed for item entries of a timeline, so they are read on first use.
        return new LibrarySource(this, user, doc, new Lazy<Dictionary<Guid, DateTime?>>(() =>
        {
            var itemIds = view.All().OfType<ItemNode>().Select(n => Visible(user, doc, n.SourceId)).OfType<Guid>().Distinct().ToList();
            return _library.Describe(user, itemIds).ToDictionary(d => d.Id, d => d.PremiereDate);
        }));
    }

    private sealed class LibrarySource : ITimelineSource
    {
        private readonly ViewBrowser _owner;
        private readonly Guid _user;
        private readonly FranchiseDocument _doc;
        private readonly Lazy<Dictionary<Guid, DateTime?>> _dates;

        public LibrarySource(ViewBrowser owner, Guid user, FranchiseDocument doc, Lazy<Dictionary<Guid, DateTime?>> dates)
        {
            _owner = owner;
            _user = user;
            _doc = doc;
            _dates = dates;
        }

        public Guid? VisibleItem(Guid sourceId) => _owner.Visible(_user, _doc, sourceId);

        public IReadOnlyList<SeasonInfo> Seasons(Guid seriesItem) => _owner.Seasons(_user, seriesItem).Select(s => new SeasonInfo(s.Id, s.IndexNumber)).ToList();

        public IReadOnlyList<EpisodeKey> Episodes(Guid seriesItem) => _owner._library.EpisodeIndex(_user, seriesItem);

        public DateTime? DateOf(Guid itemId) => _dates.Value.GetValueOrDefault(itemId);
    }

    /// <summary>The engine context of a view as one user sees the library. Read-only.</summary>
    /// <param name="user">User.</param>
    /// <param name="doc">Document (the stored one, or a draft in memory).</param>
    /// <param name="view">View.</param>
    /// <returns>The context.</returns>
    public ViewContext ContextFor(Guid user, FranchiseDocument doc, FranchiseView view) => new(view, Source(user, doc, view));

    /// <summary>Every visible entry of a view of a document (stored or a draft), uncached, with the context that built it. Read-only (date diagnostics, Phase 9.4.2).</summary>
    /// <param name="user">User.</param>
    /// <param name="doc">Document.</param>
    /// <param name="view">View of that document.</param>
    /// <param name="order">Order.</param>
    /// <returns>Entries and context.</returns>
    public (IReadOnlyList<TimelineEntry> Entries, ViewContext Context) EntriesOf(Guid user, FranchiseDocument doc, FranchiseView view, TimelineOrder order)
    {
        var ctx = ContextFor(user, doc, view);
        return (VisibleEntries(user, ctx, order), ctx);
    }

    /// <summary>
    /// A page of the timeline of a document that is NOT stored (a draft), built by the same engine and filtered to what the user can see before it pages, exactly as a saved view's timeline.
    /// Nothing is written, no collection is created, no playback record is touched.
    /// </summary>
    /// <param name="user">User.</param>
    /// <param name="doc">Document in memory.</param>
    /// <param name="view">View of that document.</param>
    /// <param name="order">Order; the view's default if null.</param>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    /// <returns>A page of entries.</returns>
    public Page<TimelineEntryDto> PreviewTimeline(Guid user, FranchiseDocument doc, FranchiseView view, TimelineOrder? order, int startIndex, int limit)
    {
        var chosen = order ?? (view.Ordering == ViewOrdering.Chronological ? TimelineOrder.Chronological : TimelineOrder.Manual);
        var entries = VisibleEntries(user, ContextFor(user, doc, view), chosen);
        return new Page<TimelineEntryDto>(Dtos(user, doc, view, entries, startIndex, limit).Where(d => d.Item is not null).ToList(), entries.Count, startIndex, RevisionOf(user, doc));
    }

    private static FranchiseException NotFound() => new(FranchiseError.NotFound, "Not found.");

    // The same answer for "absent" and "nothing visible".
    private async Task<FranchiseDocument> LoadAsync(Guid user, Guid franchiseId)
    {
        // A file written by a newer build is reported as absent to readers: they get no hint of its internals (administrators use the Admin routes).
        StoredFranchise? stored;
        try
        {
            stored = await _store.GetAsync(franchiseId).ConfigureAwait(false);
        }
        catch (FranchiseException ex) when (ex.Error == FranchiseError.Conflict)
        {
            throw NotFound();
        }

        var doc = stored?.Document ?? throw NotFound();
        return doc.Sources.Any(s => Visible(user, doc, s.Id) is not null) ? doc : throw NotFound();
    }

    private Guid? Visible(Guid user, FranchiseDocument doc, Guid sourceId)
        => doc.Sources.FirstOrDefault(s => s.Id == sourceId) is { } source && _resolver.Resolve(source.Ref).Item is { } item && _library.CanSee(user, item.Id) ? item.Id : null;

    // A season that has anchored items among its episodes, episodes the administrator hid one by one, or a range of episodes, is built from the timeline engine (one
    // season is small), so the listing, the timeline and the Play queue agree. Entries the user cannot see are dropped before paging, so totals and pages are the user's own.
    private QueryResult<BaseItemDto>? Curated(Guid user, ViewContext ctx, Guid nodeId, int seasonKey, int startIndex, int limit, bool always = false)
    {
        var anchored = ctx.View.All().OfType<ItemNode>().Any(n => n.Anchor is { } a && a.Season == seasonKey && ctx.Host(n) is { } h && h.Node.Id == nodeId);
        var trimmed = ctx.View.EntryOverrides.Any(o => o.Hidden && o.Key.NodeId == nodeId && o.Key.Season == seasonKey);
        if (!always && !anchored && !trimmed) { return null; }
        var entries = VisibleEntries(user, ctx, TimelineOrder.Manual).Where(e => e.SectionNodeId == nodeId && e.SeasonKey == seasonKey).ToList();
        return new QueryResult<BaseItemDto>(startIndex, entries.Count, _library.Describe(user, entries.Skip(startIndex).Take(limit).Select(e => e.ItemId).ToList()));
    }

    // Every season: pages are read until the reported total is reached, so nothing is cut off.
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

    // Order: sort position, then the node's place in the view, then the season (as a number, never folded into the position).
    private List<SectionDto> Build(Guid user, FranchiseDocument doc, FranchiseView view, bool flat)
    {
        var ctx = new ViewContext(view, Source(user, doc, view));
        var found = new List<(SectionDto Section, decimal Rank, int Order, long Season)>();
        // Entries per season section (episodes the user can see, minus hidden ones, plus anchored items): computed once, only for the flat presentation.
        Dictionary<(Guid Node, int? Season), (int All, int Episodes)>? counts = null;
        (int All, int Episodes) CountOf(Guid node, int? season)
        {
            counts ??= StoredEntries(user, doc, view, TimelineOrder.Manual).Where(e => e.Kind == EntryKind.Episode || e.SectionNodeId != e.NodeId)
                .GroupBy(e => (e.SectionNodeId, e.SeasonKey)).ToDictionary(g => (g.Key.SectionNodeId, g.Key.SeasonKey), g => (g.Count(), g.Count(e => e.Kind == EntryKind.Episode)));
            return counts.GetValueOrDefault((node, season));
        }

        // Jellyfin's season item counts the watched and unwatched episodes of the whole season. A section that shows only some of them (a range of episodes, or
        // episodes the administrator hid) gets a copy whose watched state describes its own episodes, so its badge says how many of THESE are left to watch.
        BaseItemDto Own(BaseItemDto native, Guid node, int season, bool ranged)
        {
            if (native.UserData is null || (!ranged && !view.EntryOverrides.Any(o => o.Hidden && o.Key.NodeId == node && o.Key.Season == season))) { return native; }
            var episodes = StoredEntries(user, doc, view, TimelineOrder.Manual).Where(e => e.Kind == EntryKind.Episode && e.SectionNodeId == node && e.SeasonKey == season).Select(e => e.ItemId).ToList();
            var unplayed = _library.Describe(user, episodes).Count(d => d.UserData?.Played != true);
            var copy = System.Text.Json.JsonSerializer.Deserialize<BaseItemDto>(System.Text.Json.JsonSerializer.Serialize(native))!;
            copy.UserData = System.Text.Json.JsonSerializer.Deserialize<UserItemDataDto>(System.Text.Json.JsonSerializer.Serialize(native.UserData))!;
            copy.UserData.UnplayedItemCount = unplayed;
            copy.UserData.Played = episodes.Count > 0 && unplayed == 0;
            copy.UserData.PlayedPercentage = episodes.Count > 0 ? 100.0 * (episodes.Count - unplayed) / episodes.Count : null;
            copy.ChildCount = episodes.Count;
            return copy;
        }


        for (var i = 0; i < view.Nodes.Count; i++)
        {
            switch (view.Nodes[i])
            {
                case SeriesNode series when Visible(user, doc, series.SourceId) is { } seriesItem:
                    if (flat)
                    {
                        foreach (var (key, season) in Keyed(Seasons(user, seriesItem)))
                        {
                            var n = CountOf(series.Id, key);
                            Add(found, ctx, i, series.Id, key, SectionKind.Season, Own(season, series.Id, key, false), null, null, n.All, i, null, n.Episodes);
                        }
                    }
                    else
                    {
                        Add(found, ctx, i, series.Id, null, SectionKind.Series, _library.Describe(user, [seriesItem]).FirstOrDefault(), null, null, null, i);
                    }

                    break;
                case SeasonNode season when Visible(user, doc, season.SourceId) is { } seriesItem
                    && Keyed(Seasons(user, seriesItem)).FirstOrDefault(s => s.Key == season.SeasonNumber).Season is { } native:
                    var seasonCount = CountOf(season.Id, season.SeasonNumber);
                    Add(found, ctx, i, season.Id, null, SectionKind.Season, Own(native, season.Id, season.SeasonNumber, season.IsRanged), null, null, seasonCount.All, i, null, seasonCount.Episodes, RangeLabel(season));
                    break;
                case ItemNode item when ctx.IsHosted(item) || ctx.IsDuplicate(item):
                    break; // Sits among the episodes of its anchor's section, or repeats an earlier entry.
                case ItemNode item when Visible(user, doc, item.SourceId) is { } itemId:
                    Add(found, ctx, i, item.Id, null, SectionKind.Item, _library.Describe(user, [itemId]).FirstOrDefault(), item.Category, null, null, i);
                    break;
                case GroupNode group:
                    var count = group.Children.Count(c => Visible(user, doc, c.SourceId) is not null && !ctx.IsHidden(c.Id, null) && !ctx.IsDuplicate(c));
                    if (count > 0)
                    {
                        Add(found, ctx, i, group.Id, null, SectionKind.Group, null, null, group.Kind, count, i, group.Name);
                    }

                    break;
            }
        }

        return found.OrderBy(f => f.Rank).ThenBy(f => f.Order).ThenBy(f => f.Season).Select(f => f.Section).ToList();
    }

    /// <summary>What a season entry limited to a range of episodes adds to the season's name, such as "Episodes 1–12"; null for a whole season.</summary>
    /// <param name="season">Season entry.</param>
    /// <returns>The label, or null.</returns>
    public static string? RangeLabel(SeasonNode season) => (season.FirstEpisode, season.LastEpisode) switch
    {
        (null, null) => null,
        ({ } a, { } b) when a == b => $"Episode {a}",
        ({ } a, { } b) => $"Episodes {a}\u2013{b}",
        ({ } a, null) => $"Episodes {a} onwards",
        (null, { } b) => $"Episodes up to {b}"
    };

    private static void Add(List<(SectionDto, decimal, int, long)> found, ViewContext ctx, int order, Guid nodeId, int? season, SectionKind kind,
        BaseItemDto? native, EntryCategory? category, GroupKind? groupKind, int? count, decimal rank, string? groupName = null, int? episodes = null, string? range = null)
    {
        var key = new SectionKey(nodeId, kind == SectionKind.Season && ctx.View.Nodes[order] is SeriesNode ? season : null);
        if (ctx.IsHidden(key.NodeId, key.SeasonNumber)) { return; }
        var over = ctx.View.SectionOverrides.FirstOrDefault(o => o.Key == key);

        var position = over?.Position is { } p ? (decimal)p : rank;
        found.Add((
            new SectionDto(nodeId, key.SeasonNumber, kind, over?.DisplayName ?? (range is null ? native?.Name ?? groupName : $"{native?.Name} \u00b7 {range}"), native?.Name ?? groupName,
                over?.DisplayNumber ?? native?.IndexNumber, (double)position, category, groupKind, count, native, episodes),
            position, order, TimelineEngine.SeasonOrder(season ?? 0)));
    }
}
