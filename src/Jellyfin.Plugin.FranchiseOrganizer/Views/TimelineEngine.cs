using Jellyfin.Plugin.FranchiseOrganizer.Model;

namespace Jellyfin.Plugin.FranchiseOrganizer.Views;

/// <summary>Which order a timeline follows.</summary>
public enum TimelineOrder
{
    /// <summary>Sections in view order (with position overrides), entries within them.</summary>
    Manual,

    /// <summary>By date; the manual structure breaks ties.</summary>
    Chronological
}

/// <summary>What an entry is.</summary>
public enum EntryKind
{
    /// <summary>An episode of a series or season node.</summary>
    Episode,

    /// <summary>A standalone item: a movie, or an episode placed on its own.</summary>
    Item
}

/// <summary>Where an entry's sort date came from.</summary>
public enum DateSource
{
    /// <summary>No date: the entry sorts after every dated one in chronological order.</summary>
    None,

    /// <summary>Jellyfin's premiere date.</summary>
    Jellyfin,

    /// <summary>An administrator's correction.</summary>
    Override,

    /// <summary>Taken from the neighbouring episodes of the same series.</summary>
    Inherited
}

/// <summary>An episode as the engine sees it: enough to order, nothing more.</summary>
/// <param name="Id">Item ID.</param>
/// <param name="SeasonId">Season item ID.</param>
/// <param name="Season">Season number; null for an unnumbered season.</param>
/// <param name="Episode">Episode number.</param>
/// <param name="Date">Premiere date.</param>
/// <param name="EpisodeEnd">Last episode number of a multi-episode file (S01E05E06 has Episode 5 and EpisodeEnd 6); null for a single episode.</param>
public sealed record EpisodeKey(Guid Id, Guid SeasonId, int? Season, int? Episode, DateTime? Date, int? EpisodeEnd = null)
{
    /// <summary>The last episode number the file covers.</summary>
    public int? Last => Episode is { } first ? Math.Max(first, EpisodeEnd ?? first) : null;

    /// <summary>Whether the file covers an episode number.</summary>
    /// <param name="number">Episode number.</param>
    /// <returns>True if it lies within the file's range.</returns>
    public bool Covers(int number) => Episode is { } first && number >= first && number <= Last;
}

/// <summary>A season as the engine sees it.</summary>
/// <param name="Id">Item ID.</param>
/// <param name="Number">Season number; null if unnumbered.</param>
public sealed record SeasonInfo(Guid Id, int? Number);

/// <summary>One entry of a timeline.</summary>
/// <param name="ItemId">The Jellyfin item to play.</param>
/// <param name="NodeId">The node that owns the entry (the item node for items).</param>
/// <param name="SectionNodeId">The node whose section contains the entry (differs from the owner for an anchored item).</param>
/// <param name="SeasonKey">Season key of the section, if any.</param>
/// <param name="Episode">Episode number.</param>
/// <param name="Kind">Kind.</param>
/// <param name="Date">Sort date used.</param>
/// <param name="Source">Where it came from.</param>
public sealed record TimelineEntry(Guid ItemId, Guid NodeId, Guid SectionNodeId, int? SeasonKey, int? Episode, EntryKind Kind, DateTime? Date, DateSource Source);

/// <summary>What the engine needs from the library, for one user.</summary>
public interface ITimelineSource
{
    /// <summary>The item a source resolves to, if the user may see it.</summary>
    /// <param name="sourceId">Source.</param>
    /// <returns>Item ID or null.</returns>
    Guid? VisibleItem(Guid sourceId);

    /// <summary>Every season of a series, in Jellyfin's order.</summary>
    /// <param name="seriesItem">Series.</param>
    /// <returns>Seasons.</returns>
    IReadOnlyList<SeasonInfo> Seasons(Guid seriesItem);

    /// <summary>Every episode the user can see.</summary>
    /// <param name="seriesItem">Series.</param>
    /// <returns>Episodes.</returns>
    IReadOnlyList<EpisodeKey> Episodes(Guid seriesItem);

    /// <summary>The premiere date of a standalone item.</summary>
    /// <param name="itemId">Item.</param>
    /// <returns>Date or null.</returns>
    DateTime? DateOf(Guid itemId);
}

/// <summary>
/// What every presentation of a view must agree on, for one user: which sections are hidden, which item nodes are
/// duplicates, and which node hosts an anchored item. The timeline, the flat and grouped sections and the section
/// item lists all use one instance, so they cannot disagree (D-034).
/// </summary>
public sealed class ViewContext
{
    private readonly HashSet<SectionKey> _hidden;
    private readonly Dictionary<Guid, (IReadOnlyList<EpisodeKey> Episodes, Dictionary<Guid, int> Keys)> _series = new();
    private readonly Dictionary<Guid, HashSet<int>> _seasonKeys = new();
    private readonly Dictionary<Guid, (int Index, ViewNode Node)?> _hosts = new();
    private HashSet<Guid>? _duplicates;

    /// <summary>Initializes a new instance of the <see cref="ViewContext"/> class.</summary>
    /// <param name="view">View.</param>
    /// <param name="source">Library access as the requesting user.</param>
    public ViewContext(FranchiseView view, ITimelineSource source)
    {
        View = view;
        Source = source;
        _hidden = view.SectionOverrides.Where(o => o.Hidden).Select(o => o.Key).ToHashSet();
    }

    /// <summary>Gets the view.</summary>
    public FranchiseView View { get; }

    /// <summary>Gets the library access.</summary>
    public ITimelineSource Source { get; }

    /// <summary>
    /// Whether a section is hidden. Hiding a series node with no season (the whole series) hides every season of it.
    /// </summary>
    /// <param name="node">Node.</param>
    /// <param name="season">Season key of a series node's section; null for the node itself.</param>
    /// <returns>True if hidden.</returns>
    public bool IsHidden(Guid node, int? season) => _hidden.Contains(new SectionKey(node, season)) || _hidden.Contains(new SectionKey(node, null));

    /// <summary>Episodes and season keys of a series, cached for the request.</summary>
    /// <param name="item">Series item.</param>
    /// <returns>Episodes and the season key of each season item.</returns>
    public (IReadOnlyList<EpisodeKey> Episodes, Dictionary<Guid, int> Keys) Series(Guid item)
    {
        if (!_series.TryGetValue(item, out var found))
        {
            found = (Source.Episodes(item), TimelineEngine.SeasonKeys(Source.Seasons(item)));
            _series[item] = found;
        }

        return found;
    }

    /// <summary>The season key of an episode: its season item's key, else its own season number, else -1.</summary>
    /// <param name="item">Series item.</param>
    /// <param name="episode">Episode.</param>
    /// <returns>Season key.</returns>
    public int SeasonKeyOf(Guid item, EpisodeKey episode) => Series(item).Keys.TryGetValue(episode.SeasonId, out var key) ? key : episode.Season ?? -1;

    /// <summary>Whether the user's library has a season with this key under the series.</summary>
    /// <param name="item">Series item.</param>
    /// <param name="season">Season key.</param>
    /// <returns>True if the season exists.</returns>
    public bool SeasonExists(Guid item, int season)
    {
        if (!_seasonKeys.TryGetValue(item, out var keys))
        {
            keys = TimelineEngine.SeasonKeys(Source.Seasons(item)).Values.ToHashSet();
            _seasonKeys[item] = keys;
        }

        return keys.Contains(season);
    }

    /// <summary>
    /// Whether an item node repeats an item shown by an earlier item node (by resolved item, not source). The first one
    /// in view order stays; later ones are left out of sections and of the timeline.
    /// </summary>
    /// <param name="node">Item node.</param>
    /// <returns>True for a repeat.</returns>
    public bool IsDuplicate(ItemNode node)
    {
        if (_duplicates is null)
        {
            _duplicates = [];
            var seen = new HashSet<Guid>();
            var shown = View.Nodes.Where(n => !IsHidden(n.Id, null))
                .SelectMany(n => n is GroupNode g ? g.Children.Where(c => !IsHidden(c.Id, null)) : n is ItemNode i ? [i] : Array.Empty<ItemNode>());
            foreach (var item in shown)
            {
                if (Source.VisibleItem(item.SourceId) is { } id && !seen.Add(id)) { _duplicates.Add(item.Id); }
            }
        }

        return _duplicates.Contains(node.Id);
    }

    /// <summary>
    /// The node whose section an anchored item joins for this user: the first node, in view order, that shows the
    /// anchor's series and season, is visible to the user, whose season exists, and that is not hidden. Among season entries
    /// limited to a range of episodes, the first whose range holds the anchor's episode (by the file that covers it) is
    /// chosen; a range that does not hold it is used only when no entry does. Null if there is none, in which case the item
    /// keeps its own place.
    /// </summary>
    /// <param name="node">Item node.</param>
    /// <returns>Index and node, or null.</returns>
    public (int Index, ViewNode Node)? Host(ItemNode node)
    {
        if (node.Anchor is not { } anchor) { return null; }
        if (_hosts.TryGetValue(node.Id, out var known)) { return known; }

        (int, ViewNode)? host = null;
        (int, ViewNode)? outside = null;
        if (Source.VisibleItem(anchor.SourceId) is { } anchorItem && SeasonExists(anchorItem, anchor.Season))
        {
            // A multi-episode file is one entry: the range that holds the file's first number holds the anchor.
            var number = Series(anchorItem).Episodes.Where(e => SeasonKeyOf(anchorItem, e) == anchor.Season && e.Covers(anchor.Episode)).OrderBy(e => e.Episode).FirstOrDefault()?.Episode ?? anchor.Episode;
            for (var i = 0; i < View.Nodes.Count && host is null; i++)
            {
                switch (View.Nodes[i])
                {
                    case SeriesNode s when Source.VisibleItem(s.SourceId) == anchorItem && !IsHidden(s.Id, anchor.Season):
                        host = (i, View.Nodes[i]);
                        break;
                    case SeasonNode t when t.SeasonNumber == anchor.Season && Source.VisibleItem(t.SourceId) == anchorItem && !IsHidden(t.Id, null):
                        if (t.Includes(number)) { host = (i, t); }
                        else { outside ??= (i, t); }
                        break;
                }
            }
        }

        host ??= outside;
        _hosts[node.Id] = host;
        return host;
    }

    /// <summary>Whether an item node sits among the episodes of a section for this user.</summary>
    /// <param name="node">Item node.</param>
    /// <returns>True if it has a host.</returns>
    public bool IsHosted(ItemNode node) => Host(node) is not null;
}

/// <summary>
/// Orders the entries of a view (D-033, D-034). The result is a strict total order that depends only on the document
/// and the library data: every comparison ends with the item ID. Seasons are compared as numbers, never folded into a
/// decimal, so any season number (a year, for instance) orders correctly.
/// </summary>
public sealed class TimelineEngine
{
    private const long UnnumberedBase = 1L << 20;
    private const long NodeSpan = 10_000_000;

    /// <summary>
    /// Season keys: a numbered season is its number; unnumbered seasons are -1, -2, ... in Jellyfin's order.
    /// </summary>
    /// <param name="seasons">Seasons in Jellyfin's order.</param>
    /// <returns>Season item ID to key.</returns>
    public static Dictionary<Guid, int> SeasonKeys(IReadOnlyList<SeasonInfo> seasons)
    {
        var keys = new Dictionary<Guid, int>();
        var unnumbered = 0;
        foreach (var season in seasons)
        {
            keys[season.Id] = season.Number ?? -(++unnumbered);
        }

        return keys;
    }

    /// <summary>The place of a season key in the order of seasons: numbered seasons by number, then unnumbered ones in Jellyfin's order.</summary>
    /// <param name="key">Season key.</param>
    /// <returns>An order that compares as an integer.</returns>
    public static long SeasonOrder(int key) => key >= 0 ? key : UnnumberedBase + -(long)key;

    /// <summary>Builds the ordered, de-duplicated entries of a view.</summary>
    /// <param name="view">View.</param>
    /// <param name="order">Order.</param>
    /// <param name="source">Library access.</param>
    /// <returns>Entries.</returns>
    public IReadOnlyList<TimelineEntry> Build(FranchiseView view, TimelineOrder order, ITimelineSource source) => Build(new ViewContext(view, source), order);

    /// <summary>Builds the ordered, de-duplicated entries of a view.</summary>
    /// <param name="context">View context.</param>
    /// <param name="order">Order.</param>
    /// <returns>Entries.</returns>
    public IReadOnlyList<TimelineEntry> Build(ViewContext context, TimelineOrder order)
    {
        var drafts = Collect(context);
        if (order == TimelineOrder.Chronological)
        {
            FillDates(drafts);
            drafts.Sort(Chronological);
        }
        else
        {
            drafts.Sort(Manual);
        }

        var seen = new HashSet<Guid>();
        return drafts.Where(d => seen.Add(d.ItemId))
            .Select(d => new TimelineEntry(d.ItemId, d.NodeId, d.SectionNodeId, d.SeasonKey, d.Episode, d.Kind, d.Date, d.Source))
            .ToList();
    }

    private static int Manual(Draft a, Draft b)
    {
        var c = a.Rank.CompareTo(b.Rank);
        return c != 0 ? c : Structure(a, b);
    }

    private static int Chronological(Draft a, Draft b)
    {
        var c = (a.Date is null).CompareTo(b.Date is null);
        c = c != 0 || a.Date is null ? c : a.Date.Value.CompareTo(b.Date!.Value);
        return c != 0 ? c : Structure(a, b);
    }

    // Node, season, place among the episodes, then Jellyfin's own order within the node, then the ID.
    private static int Structure(Draft a, Draft b)
    {
        var c = a.NodeIndex.CompareTo(b.NodeIndex);
        c = c != 0 ? c : SeasonOrder(a.SeasonKey ?? 0).CompareTo(SeasonOrder(b.SeasonKey ?? 0));
        c = c != 0 ? c : a.Sub.CompareTo(b.Sub);
        c = c != 0 ? c : a.OwnIndex.CompareTo(b.OwnIndex);
        return c != 0 ? c : a.ItemId.CompareTo(b.ItemId);
    }

    /// <summary>
    /// The override that applies to an episode file. A file covering several numbers is addressed by any of them; the
    /// override on its first number wins, otherwise the one on the lowest number it covers. One override applies whole.
    /// </summary>
    /// <param name="overrides">Overrides by key.</param>
    /// <param name="node">Node.</param>
    /// <param name="season">Season key.</param>
    /// <param name="episode">The file.</param>
    /// <returns>The override, if any.</returns>
    public static EntryOverride? OverrideOf(IReadOnlyDictionary<EntryKey, EntryOverride> overrides, Guid node, int season, EpisodeKey episode)
    {
        if (episode.Episode is not { } first) { return null; }
        var last = Math.Min(episode.Last ?? first, first + 1000);
        for (var n = first; n <= last; n++)
        {
            if (overrides.TryGetValue(new EntryKey(node, season, n), out var found)) { return found; }
        }

        return null;
    }

    private static List<Draft> Collect(ViewContext ctx)
    {
        var view = ctx.View;
        var src = ctx.Source;
        var drafts = new List<Draft>();
        var positions = view.SectionOverrides.Where(o => o.Position is not null).ToDictionary(o => o.Key, o => (decimal)o.Position!.Value);
        var entries = view.EntryOverrides.ToDictionary(o => o.Key);

        decimal Rank(Guid node, int? season, decimal fallback)
            => positions.TryGetValue(new SectionKey(node, season), out var p) ? p : fallback;

        Draft? Episode(EpisodeKey e, Guid node, Guid series, int index, int ordinal, int key, decimal rank)
        {
            var over = OverrideOf(entries, node, key, e);
            return over?.Hidden == true ? null : new Draft
            {
                ItemId = e.Id, NodeId = node, SectionNodeId = node, NodeIndex = index, SeasonKey = key, Episode = e.Episode, Kind = EntryKind.Episode, Rank = rank,
                Sub = (e.Episode ?? 99999) * 2m, OwnIndex = (index * NodeSpan) + ordinal, Date = over?.Date ?? e.Date, Source = over?.Date is not null ? DateSource.Override : e.Date is not null ? DateSource.Jellyfin : DateSource.None,
                Stream = series
            };
        }

        for (var i = 0; i < view.Nodes.Count; i++)
        {
            switch (view.Nodes[i])
            {
                case SeriesNode series when src.VisibleItem(series.SourceId) is { } item:
                    var episodes = ctx.Series(item).Episodes;
                    for (var n = 0; n < episodes.Count; n++)
                    {
                        var key = ctx.SeasonKeyOf(item, episodes[n]);
                        if (ctx.IsHidden(series.Id, key)) { continue; }
                        if (Episode(episodes[n], series.Id, item, i, n, key, Rank(series.Id, key, i)) is { } d) { drafts.Add(d); }
                    }

                    break;
                case SeasonNode season when src.VisibleItem(season.SourceId) is { } item && !ctx.IsHidden(season.Id, null):
                    var seasonEpisodes = ctx.Series(item).Episodes;
                    for (var n = 0; n < seasonEpisodes.Count; n++)
                    {
                        if (ctx.SeasonKeyOf(item, seasonEpisodes[n]) != season.SeasonNumber || !season.Includes(seasonEpisodes[n].Episode)) { continue; }
                        if (Episode(seasonEpisodes[n], season.Id, item, i, n, season.SeasonNumber, Rank(season.Id, null, i)) is { } d) { drafts.Add(d); }
                    }

                    break;
                case ItemNode itemNode when !ctx.IsHidden(itemNode.Id, null):
                    AddItem(itemNode, i, null, 0);
                    break;
                case GroupNode group when !ctx.IsHidden(group.Id, null):
                    for (var c = 0; c < group.Children.Count; c++)
                    {
                        if (!ctx.IsHidden(group.Children[c].Id, null)) { AddItem(group.Children[c], i, group, c); }
                    }

                    break;
            }
        }

        void AddItem(ItemNode node, int index, GroupNode? group, int child)
        {
            if (src.VisibleItem(node.SourceId) is not { } id || ctx.IsDuplicate(node)) { return; }
            entries.TryGetValue(new EntryKey(node.Id, null, null), out var over);
            if (over?.Hidden == true) { return; }

            var draft = new Draft
            {
                ItemId = id, NodeId = node.Id, SectionNodeId = group?.Id ?? node.Id, NodeIndex = index, Kind = EntryKind.Item, OwnIndex = (index * NodeSpan) + child, Sub = child,
                Rank = Rank(group?.Id ?? node.Id, null, index), Date = over?.Date ?? src.DateOf(id), Stream = node.Id
            };
            draft.Source = over?.Date is not null ? DateSource.Override : draft.Date is not null ? DateSource.Jellyfin : DateSource.None;

            // Anchored: join the stream of the host the user can see, at the anchor's place. Without one it keeps its own place.
            if (group is null && node.Anchor is { } anchor && ctx.Host(node) is { } host)
            {
                var (hostIndex, hostNode) = host;
                var hostItem = src.VisibleItem(ViewNodes.SourceOf(hostNode)!.Value)!.Value;
                var seriesNode = hostNode is SeriesNode;
                draft.SectionNodeId = hostNode.Id;
                draft.NodeIndex = hostIndex;
                draft.SeasonKey = anchor.Season;
                draft.Stream = hostItem;
                draft.Rank = Rank(hostNode.Id, seriesNode ? anchor.Season : null, hostIndex);
                draft.Episode = anchor.Episode;

                // A multi-episode file is one playable item: "before N" goes before the file that covers N, "after N" after it.
                var file = ctx.Series(hostItem).Episodes.Where(e => ctx.SeasonKeyOf(hostItem, e) == anchor.Season && e.Covers(anchor.Episode)).OrderBy(e => e.Episode).FirstOrDefault();
                var at = file?.Episode ?? anchor.Episode;
                draft.Sub = (at * 2m) + (anchor.Placement == AnchorPlacement.After ? 1m : -1m);
            }

            drafts.Add(draft);
        }

        return drafts;
    }

    // Undated episodes take the date of the entry before them in the same series, across every node that shows it
    // (the first dated one, if they lead).
    private static void FillDates(List<Draft> drafts)
    {
        foreach (var stream in drafts.Where(d => d.Kind == EntryKind.Episode || d.SectionNodeId != d.NodeId).GroupBy(d => d.Stream))
        {
            var ordered = stream.OrderBy(d => SeasonOrder(d.SeasonKey ?? 0)).ThenBy(d => d.Sub).ThenBy(d => d.NodeIndex).ThenBy(d => d.OwnIndex).ThenBy(d => d.ItemId).ToList();
            DateTime? last = null;
            foreach (var d in ordered)
            {
                if (d.Date is { } date) { last = date; }
                else if (last is { } inherited) { d.Date = inherited; d.Source = DateSource.Inherited; }
            }

            var first = ordered.FirstOrDefault(d => d.Date is not null && d.Source != DateSource.Inherited);
            if (first is not null)
            {
                foreach (var d in ordered.TakeWhile(d => d != first).Where(d => d.Date is null))
                {
                    d.Date = first.Date;
                    d.Source = DateSource.Inherited;
                }
            }
        }
    }

    private sealed class Draft
    {
        public Guid ItemId { get; init; }

        public Guid NodeId { get; init; }

        public Guid SectionNodeId { get; set; }

        public Guid Stream { get; set; }

        public int NodeIndex { get; set; }

        public int? SeasonKey { get; set; }

        public int? Episode { get; set; }

        public EntryKind Kind { get; init; }

        public decimal Rank { get; set; }

        public decimal Sub { get; set; }

        public long OwnIndex { get; init; }

        public DateTime? Date { get; set; }

        public DateSource Source { get; set; }
    }
}
