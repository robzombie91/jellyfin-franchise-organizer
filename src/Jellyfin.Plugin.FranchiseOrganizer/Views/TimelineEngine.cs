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
public sealed record EpisodeKey(Guid Id, Guid SeasonId, int? Season, int? Episode, DateTime? Date);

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
/// Orders the entries of a view (D-033). The result is a strict total order that depends only on the document and
/// the library data: every comparison ends with the item ID, and positions are compared as decimals.
/// </summary>
public sealed class TimelineEngine
{
    private const decimal UnnumberedBase = 0.9995m;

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

    /// <summary>The order offset of a season key: numbered seasons by number, unnumbered ones after them.</summary>
    /// <param name="key">Season key.</param>
    /// <returns>Offset below 1.</returns>
    public static decimal Offset(int key) => key >= 0 ? key / 1000m : UnnumberedBase + (-key / 1_000_000m);

    /// <summary>Builds the ordered, de-duplicated entries of a view.</summary>
    /// <param name="view">View.</param>
    /// <param name="order">Order.</param>
    /// <param name="source">Library access.</param>
    /// <returns>Entries.</returns>
    public IReadOnlyList<TimelineEntry> Build(FranchiseView view, TimelineOrder order, ITimelineSource source)
    {
        var drafts = Collect(view, source);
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
        c = c != 0 ? c : a.NodeIndex.CompareTo(b.NodeIndex);
        c = c != 0 ? c : Offset(a.SeasonKey ?? 0).CompareTo(Offset(b.SeasonKey ?? 0));
        c = c != 0 ? c : a.Sub.CompareTo(b.Sub);
        c = c != 0 ? c : a.OwnIndex.CompareTo(b.OwnIndex);
        return c != 0 ? c : a.ItemId.CompareTo(b.ItemId);
    }

    private static int Chronological(Draft a, Draft b)
    {
        var c = (a.Date is null).CompareTo(b.Date is null);
        c = c != 0 || a.Date is null ? c : a.Date.Value.CompareTo(b.Date!.Value);
        c = c != 0 ? c : a.NodeIndex.CompareTo(b.NodeIndex);
        c = c != 0 ? c : Offset(a.SeasonKey ?? 0).CompareTo(Offset(b.SeasonKey ?? 0));
        c = c != 0 ? c : a.Sub.CompareTo(b.Sub);
        c = c != 0 ? c : a.OwnIndex.CompareTo(b.OwnIndex);
        return c != 0 ? c : a.ItemId.CompareTo(b.ItemId);
    }

    private static List<Draft> Collect(FranchiseView view, ITimelineSource src)
    {
        var drafts = new List<Draft>();
        var sectionHidden = view.SectionOverrides.Where(o => o.Hidden).Select(o => o.Key).ToHashSet();
        var positions = view.SectionOverrides.Where(o => o.Position is not null).ToDictionary(o => o.Key, o => (decimal)o.Position!.Value);
        var entries = view.EntryOverrides.ToDictionary(o => o.Key);
        var episodesOf = new Dictionary<Guid, (IReadOnlyList<EpisodeKey> Episodes, Dictionary<Guid, int> Keys)>();

        (IReadOnlyList<EpisodeKey> Episodes, Dictionary<Guid, int> Keys) Series(Guid item)
        {
            if (!episodesOf.TryGetValue(item, out var found))
            {
                found = (src.Episodes(item), SeasonKeys(src.Seasons(item)));
                episodesOf[item] = found;
            }

            return found;
        }

        int KeyOf(EpisodeKey e, Dictionary<Guid, int> keys) => keys.TryGetValue(e.SeasonId, out var k) ? k : e.Season ?? -1;

        decimal Rank(Guid node, int? season, decimal fallback)
            => positions.TryGetValue(new SectionKey(node, season), out var p) ? p : fallback;

        bool Hidden(Guid node, int? season) => sectionHidden.Contains(new SectionKey(node, season)) || sectionHidden.Contains(new SectionKey(node, null));

        Draft Episode(EpisodeKey e, Guid node, int index, int key, decimal rank)
        {
            entries.TryGetValue(new EntryKey(node, key, e.Episode), out var over);
            return over?.Hidden == true ? null! : new Draft
            {
                ItemId = e.Id, NodeId = node, SectionNodeId = node, NodeIndex = index, SeasonKey = key, Episode = e.Episode, Kind = EntryKind.Episode, Rank = rank,
                Sub = (e.Episode ?? 99999) * 2m, OwnIndex = index, Date = over?.Date ?? e.Date, Source = over?.Date is not null ? DateSource.Override : e.Date is not null ? DateSource.Jellyfin : DateSource.None,
                Stream = node
            };
        }

        for (var i = 0; i < view.Nodes.Count; i++)
        {
            switch (view.Nodes[i])
            {
                case SeriesNode series when src.VisibleItem(series.SourceId) is { } item:
                    var (episodes, keys) = Series(item);
                    foreach (var e in episodes)
                    {
                        var key = KeyOf(e, keys);
                        if (Hidden(series.Id, key)) { continue; }
                        if (Episode(e, series.Id, i, key, Rank(series.Id, key, i + Offset(key))) is { } d) { drafts.Add(d); }
                    }

                    break;
                case SeasonNode season when src.VisibleItem(season.SourceId) is { } item && !Hidden(season.Id, null):
                    var (seasonEpisodes, seasonKeys) = Series(item);
                    foreach (var e in seasonEpisodes.Where(e => KeyOf(e, seasonKeys) == season.SeasonNumber))
                    {
                        if (Episode(e, season.Id, i, season.SeasonNumber, Rank(season.Id, null, i)) is { } d) { drafts.Add(d); }
                    }

                    break;
                case ItemNode itemNode when !Hidden(itemNode.Id, null):
                    AddItem(itemNode, i, null, 0);
                    break;
                case GroupNode group when !Hidden(group.Id, null):
                    for (var c = 0; c < group.Children.Count; c++)
                    {
                        if (!Hidden(group.Children[c].Id, null)) { AddItem(group.Children[c], i, group, c); }
                    }

                    break;
            }
        }

        void AddItem(ItemNode node, int index, GroupNode? group, int child)
        {
            if (src.VisibleItem(node.SourceId) is not { } id) { return; }
            entries.TryGetValue(new EntryKey(node.Id, null, null), out var over);
            if (over?.Hidden == true) { return; }

            var draft = new Draft
            {
                ItemId = id, NodeId = node.Id, SectionNodeId = group?.Id ?? node.Id, NodeIndex = index, Kind = EntryKind.Item, OwnIndex = index * 10_000 + child, Sub = child,
                Rank = Rank(group?.Id ?? node.Id, null, index), Date = over?.Date ?? src.DateOf(id), Stream = node.Id
            };
            draft.Source = over?.Date is not null ? DateSource.Override : draft.Date is not null ? DateSource.Jellyfin : DateSource.None;

            // Anchored: join the stream of the first node that shows that series, at the anchor's place.
            if (node.Anchor is { } anchor && group is null)
            {
                var host = Host(view, node, anchor);
                if (host is null) { drafts.Add(draft); return; }
                var (hostIndex, hostNode) = host.Value;
                if (Hidden(hostNode.Id, hostNode is SeriesNode ? anchor.Season : null)) { return; }
                draft.SectionNodeId = hostNode.Id;
                draft.NodeIndex = hostIndex;
                draft.SeasonKey = anchor.Season;
                draft.Stream = hostNode.Id;
                draft.Rank = Rank(hostNode.Id, hostNode is SeriesNode ? anchor.Season : null, hostNode is SeriesNode ? hostIndex + Offset(anchor.Season) : hostIndex);
                draft.Episode = anchor.Episode;
                draft.Sub = (anchor.Episode * 2m) + (anchor.Placement == AnchorPlacement.After ? 1m : -1m);
            }

            drafts.Add(draft);
        }

        return drafts;
    }

    /// <summary>The node whose section an anchored item joins, if the view shows that series.</summary>
    /// <param name="view">View.</param>
    /// <param name="node">Item node.</param>
    /// <param name="anchor">Anchor.</param>
    /// <returns>Index and node, or null.</returns>
    public static (int Index, ViewNode Node)? Host(FranchiseView view, ItemNode node, EpisodeAnchor anchor)
    {
        for (var i = 0; i < view.Nodes.Count; i++)
        {
            if (view.Nodes[i] is SeriesNode s && s.SourceId == anchor.SourceId) { return (i, s); }
        }

        for (var i = 0; i < view.Nodes.Count; i++)
        {
            if (view.Nodes[i] is SeasonNode s && s.SourceId == anchor.SourceId && s.SeasonNumber == anchor.Season) { return (i, s); }
        }

        _ = node;
        return null;
    }

    // Undated episodes take the date of the entry before them in the same series (the first dated one, if they lead).
    private static void FillDates(List<Draft> drafts)
    {
        foreach (var stream in drafts.Where(d => d.Kind == EntryKind.Episode || d.SectionNodeId != d.NodeId).GroupBy(d => d.Stream))
        {
            var ordered = stream.OrderBy(d => Offset(d.SeasonKey ?? 0)).ThenBy(d => d.Sub).ThenBy(d => d.OwnIndex).ThenBy(d => d.ItemId).ToList();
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

        public int OwnIndex { get; init; }

        public DateTime? Date { get; set; }

        public DateSource Source { get; set; }
    }
}
