using System.Globalization;
using System.Text;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;

namespace Jellyfin.Plugin.FranchiseOrganizer.Services;

/// <summary>How a template title is found in this library.</summary>
public enum TitleStatus
{
    /// <summary>One verified match.</summary>
    Found,

    /// <summary>Several matches: the administrator chooses.</summary>
    Ambiguous,

    /// <summary>No match by provider ID.</summary>
    Missing
}

/// <summary>Where a template goes.</summary>
public enum TemplateTarget
{
    /// <summary>A new franchise.</summary>
    New,

    /// <summary>Replaces the sources and orders of an existing franchise.</summary>
    Replace,

    /// <summary>Adds the template's orders to an existing franchise.</summary>
    Add
}

/// <summary>What to use for a template title.</summary>
public enum TitleUse
{
    /// <summary>The default: the match if found, kept as missing if not; refused if ambiguous.</summary>
    Auto,

    /// <summary>A chosen item.</summary>
    Item,

    /// <summary>Kept as a reference with provider IDs and no item, matched when the media is added.</summary>
    Missing,

    /// <summary>Left out, with everything that depends on it.</summary>
    Omit
}

/// <summary>An item of this library a template title could use.</summary>
/// <param name="ItemId">Item.</param>
/// <param name="Name">Name.</param>
/// <param name="Year">Year.</param>
/// <param name="Path">Path (administrators only).</param>
public record TemplateCandidate(Guid ItemId, string Name, int? Year, string? Path);

/// <summary>What depends on a title: what leaving it out removes.</summary>
/// <param name="Entries">Entries in any order.</param>
/// <param name="Anchors">Anchors to its episodes (the films stay, unanchored).</param>
/// <param name="Dates">Date corrections.</param>
/// <param name="HiddenEpisodes">Hidden episodes.</param>
public record TitleDependents(int Entries, int Anchors, int Dates, int HiddenEpisodes);

/// <summary>A template title and how it is found here.</summary>
/// <param name="Key">Key.</param>
/// <param name="Kind">series, movie or episode.</param>
/// <param name="Title">Title from the template.</param>
/// <param name="Year">Year from the template.</param>
/// <param name="Ids">Provider IDs.</param>
/// <param name="Status">Found, Ambiguous or Missing.</param>
/// <param name="Candidates">Matches the caller can see.</param>
/// <param name="Dependents">What leaving it out removes.</param>
public record TitleMatch(string Key, string Kind, string? Title, int? Year, IReadOnlyDictionary<string, string> Ids, TitleStatus Status, IReadOnlyList<TemplateCandidate> Candidates, TitleDependents Dependents);

/// <summary>One order of a template, counted.</summary>
/// <param name="Name">Name.</param>
/// <param name="Chronological">By release date.</param>
/// <param name="Hidden">Hidden from users.</param>
/// <param name="Entries">Entries, group members included.</param>
/// <param name="Ranges">Season entries limited to a range.</param>
/// <param name="Anchors">Anchored items.</param>
/// <param name="Groups">Groups.</param>
/// <param name="Dates">Date corrections.</param>
/// <param name="HiddenEpisodes">Hidden episodes.</param>
public record TemplateOrderSummary(string Name, bool Chronological, bool Hidden, int Entries, int Ranges, int Anchors, int Groups, int Dates, int HiddenEpisodes);

/// <summary>The existing franchise a template would replace or extend.</summary>
/// <param name="Id">ID.</param>
/// <param name="Name">Name.</param>
/// <param name="ETag">Version the preview is based on.</param>
/// <param name="Orders">Its orders.</param>
/// <param name="Entries">Entries in all orders.</param>
/// <param name="Dates">Date corrections.</param>
/// <param name="HiddenEpisodes">Hidden episodes.</param>
/// <param name="OrdersLost">Replace only: its orders with no template order of the same name (users who chose one return to the default).</param>
public record TemplateTargetSummary(Guid Id, string Name, string ETag, IReadOnlyList<string> Orders, int Entries, int Dates, int HiddenEpisodes, IReadOnlyList<string> OrdersLost);

/// <summary>Everything the preview shows. Nothing is written.</summary>
/// <param name="Name">Template name.</param>
/// <param name="Description">Template description.</param>
/// <param name="Titles">Titles.</param>
/// <param name="Orders">Orders.</param>
/// <param name="Target">The franchise replaced or extended, if any.</param>
public record TemplatePreview(string Name, string? Description, IReadOnlyList<TitleMatch> Titles, IReadOnlyList<TemplateOrderSummary> Orders, TemplateTargetSummary? Target);

/// <summary>The administrator's choice for one title.</summary>
/// <param name="Key">Title key.</param>
/// <param name="Use">What to use.</param>
/// <param name="ItemId">The item, with <see cref="TitleUse.Item"/>.</param>
public record TemplateChoice(string Key, TitleUse Use, Guid? ItemId = null);

/// <summary>A template made from a franchise, with what could not be carried.</summary>
/// <param name="Template">Template.</param>
/// <param name="Warnings">Things to check before sharing.</param>
public record TemplateExport(FranchiseTemplate Template, IReadOnlyList<string> Warnings);

/// <summary>Templates (D-053): made from a franchise, previewed against this library, and applied as a new franchise or onto an existing one.</summary>
public sealed class TemplateService
{
    private readonly ILibraryGateway _library;
    private readonly ReferenceResolver _resolver;

    /// <summary>Initializes a new instance of the <see cref="TemplateService"/> class.</summary>
    /// <param name="library">Library.</param>
    /// <param name="resolver">Resolver.</param>
    public TemplateService(ILibraryGateway library, ReferenceResolver resolver)
    {
        _library = library;
        _resolver = resolver;
    }

    /// <summary>Matches every title and counts what the template holds. Writes nothing.</summary>
    /// <param name="t">Template.</param>
    /// <param name="canSee">Whether the caller can see an item.</param>
    /// <param name="target">The franchise to replace or extend, with its version.</param>
    /// <param name="mode">Where the template goes.</param>
    /// <returns>The preview.</returns>
    public TemplatePreview Preview(FranchiseTemplate t, Func<Guid, bool> canSee, (FranchiseDocument Document, string ETag)? target = null, TemplateTarget mode = TemplateTarget.New)
    {
        var titles = t.Titles.Select(title =>
        {
            var (status, candidates) = Match(title, canSee);
            return new TitleMatch(title.Key, title.Kind, title.Title, title.Year, title.Ids, status,
                candidates.Select(c => new TemplateCandidate(c.Id, c.Name, c.Year, c.Path)).ToList(), Dependents(t, title.Key));
        }).ToList();

        var orders = t.Orders.Select(o =>
        {
            var flat = o.Entries.SelectMany(e => e.Group is null ? [e] : e.Items ?? []).ToList();
            return new TemplateOrderSummary(o.Name, o.Ordering == "chronological", o.Hidden, flat.Count,
                flat.Count(e => e.Season is not null && (e.First is not null || e.Last is not null)), flat.Count(e => e.Anchor is not null), o.Entries.Count(e => e.Group is not null),
                flat.Sum(e => (e.Dates?.Count ?? 0) + (e.Date is null ? 0 : 1)), flat.Sum(e => e.HiddenEpisodes?.Count ?? 0));
        }).ToList();

        TemplateTargetSummary? summary = null;
        if (target is { } existing && mode != TemplateTarget.New)
        {
            var doc = existing.Document;
            var names = t.Orders.Select(o => o.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            summary = new TemplateTargetSummary(doc.Id, doc.Name, existing.ETag, doc.Views.Select(v => v.Name).ToList(), doc.Views.Sum(v => v.All().Count(n => n is not GroupNode)),
                doc.Views.Sum(v => v.EntryOverrides.Count(e => e.Date is not null)), doc.Views.Sum(v => v.EntryOverrides.Count(e => e.Hidden)),
                mode == TemplateTarget.Replace ? doc.Views.Where(v => !names.Contains(v.Name.Trim())).Select(v => v.Name).ToList() : []);
        }

        return new TemplatePreview(t.Name, t.Description, titles, orders, summary);
    }

    /// <summary>Builds the franchise a template describes, with the administrator's choices. The caller writes it.</summary>
    /// <param name="t">Template.</param>
    /// <param name="choices">Choices by title key; titles without one use <see cref="TitleUse.Auto"/>.</param>
    /// <param name="canSee">Whether the caller can see an item.</param>
    /// <param name="mode">Where it goes.</param>
    /// <param name="into">The existing franchise (Replace, Add).</param>
    /// <param name="name">A new name (New, Replace); null keeps the template's (New) or the franchise's (Replace).</param>
    /// <returns>The document to write.</returns>
    public FranchiseDocument Build(FranchiseTemplate t, IReadOnlyList<TemplateChoice>? choices, Func<Guid, bool> canSee, TemplateTarget mode, FranchiseDocument? into = null, string? name = null)
    {
        if (mode != TemplateTarget.New && into is null) { throw Invalid("Choose the franchise to replace or add to."); }
        var chosen = new Dictionary<string, TemplateChoice>(StringComparer.Ordinal);
        foreach (var choice in choices ?? [])
        {
            if (choice?.Key is null || t.Titles.All(x => x.Key != choice.Key)) { throw Invalid("A choice names a title the template does not have."); }
            if (!chosen.TryAdd(choice.Key, choice)) { throw Invalid($"“{choice.Key}” has two choices."); }
        }

        // Sources the result can reuse: an existing franchise's, so that a title already in it stays the same source.
        var existing = mode == TemplateTarget.New ? [] : into!.Sources.ToList();
        var existingItems = existing.Select(s => (Source: s, Item: _resolver.Resolve(s.Ref).Item?.Id)).ToList();
        var sources = mode == TemplateTarget.Add ? new List<FranchiseSource>(existing) : [];
        var byKey = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var usedItems = new Dictionary<Guid, string>();
        foreach (var title in t.Titles)
        {
            var label = title.Title ?? title.Key;
            var choice = chosen.GetValueOrDefault(title.Key) ?? new TemplateChoice(title.Key, TitleUse.Auto);
            if (!Enum.IsDefined(choice.Use)) { throw Invalid($"Unknown choice for “{label}”."); }
            MediaRef? reference;
            switch (choice.Use)
            {
                case TitleUse.Omit:
                    continue;
                case TitleUse.Missing:
                    reference = MissingRef(title);
                    break;
                case TitleUse.Item:
                    // Same message for absent, hidden and wrong kind, so the response reveals nothing.
                    if (choice.ItemId is not { } itemId || _library.GetById(itemId) is not { } item || !canSee(itemId) || item.Kind != KindOf(title.Kind))
                    {
                        throw Invalid($"The item chosen for “{label}” is not an accessible {title.Kind}.");
                    }

                    reference = item.ToRef();
                    break;
                default:
                    var (status, candidates) = Match(title, canSee);
                    reference = status switch
                    {
                        TitleStatus.Found => candidates[0].ToRef(),
                        TitleStatus.Missing => MissingRef(title),
                        _ => throw Invalid($"Several items match “{label}”: choose which one to use.")
                    };
                    break;
            }

            var target = reference.LastItemId == Guid.Empty ? (Guid?)null : reference.LastItemId;
            if (target is { } t2)
            {
                if (usedItems.TryGetValue(t2, out var other)) { throw Invalid($"“{other}” and “{label}” would use the same item. Choose another item for one of them, or leave one out."); }
                usedItems[t2] = label;
            }

            // The same item (or the same never-matched title) already in the franchise is the same source.
            var reuse = target is { } id
                ? existingItems.FirstOrDefault(e => e.Item == id).Source
                : existing.FirstOrDefault(s => ReferenceResolver.IsNeverMatched(s.Ref) && s.Ref.Kind == reference.Kind && SameIds(s.Ref.ProviderIds, reference.ProviderIds)
                    // Without IDs, only the same title is the same source: two empty ID sets say nothing about identity.
                    && (reference.ProviderIds.Count > 0 || (string.Equals(s.Ref.Title?.Trim(), reference.Title?.Trim(), StringComparison.OrdinalIgnoreCase) && s.Ref.Year == reference.Year)));
            var source = reuse ?? new FranchiseSource { Id = Guid.NewGuid(), Ref = reference };
            if (!sources.Any(s => s.Id == source.Id)) { sources.Add(source); }
            byKey[title.Key] = source.Id;
        }

        if (byKey.Count == 0) { throw Invalid("Every title is left out, so there would be nothing to show. Keep or choose at least one title."); }

        var reusable = mode == TemplateTarget.Replace ? into!.Views.ToList() : [];
        var takenNames = mode == TemplateTarget.Add ? into!.Views.Select(v => v.Name).ToList() : [];
        var views = t.Orders.Select((order, index) =>
        {
            // Replace: an order with the name of an existing one keeps its ID, so users who chose it stay on it.
            var same = reusable.FirstOrDefault(v => string.Equals(v.Name.Trim(), order.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (same is not null) { reusable.Remove(same); }
            var viewName = mode == TemplateTarget.Add ? Unclashed(order.Name, takenNames) : order.Name;
            takenNames.Add(viewName);
            return ViewEditor.Pruned(View(order, same?.Id ?? Guid.NewGuid(), viewName, byKey) with { Hidden = order.Hidden && (mode == TemplateTarget.Add || index > 0) });
        }).ToList();

        var document = mode switch
        {
            TemplateTarget.New => FranchiseEditor.Empty() with { Name = (name ?? t.Name).Trim(), Sources = sources, Views = views },
            TemplateTarget.Replace => into! with { Name = (name ?? into.Name).Trim(), Sources = sources, Views = views },
            _ => into! with { Sources = sources, Views = [.. into.Views, .. views] }
        };

        // A kept title that no order uses would be in the collection but in no viewing order, and the next edit would drop
        // it silently. Only titles the template brought are dropped; the franchise's own sources are left as they were.
        var used = document.Views.SelectMany(v => v.All()).SelectMany(n => new[] { ViewNodes.SourceOf(n), ViewNodes.AnchorSourceOf(n) }).OfType<Guid>().ToHashSet();
        document = document with { Sources = document.Sources.Where(s => used.Contains(s.Id) || existing.Any(e => e.Id == s.Id && mode == TemplateTarget.Add)).ToList() };
        if (document.Sources.Count == 0) { throw Invalid("No viewing order uses any of the kept titles, so there would be nothing to show."); }

        // The limit applies to what is kept: titles no order uses were dropped above and do not count.
        if (document.Sources.Count > FranchiseEditor.MaxSources) { throw Invalid($"A franchise can have at most {FranchiseEditor.MaxSources} titles; this would make {document.Sources.Count}."); }

        if (document.Views.Count > DocumentValidator.MaxViews) { throw Invalid($"A franchise can have at most {DocumentValidator.MaxViews} viewing orders; this would make {document.Views.Count}."); }
        var check = document with { Revision = Math.Max(1, document.Revision), SchemaVersion = FranchiseDocument.RequiredSchema(document) };
        if (DocumentValidator.Validate(check, check.Id) is { } problem) { throw Invalid($"The result is not a valid franchise ({problem})."); }
        return document;
    }

    /// <summary>Makes a template from a franchise. Nothing specific to this server is included.</summary>
    /// <param name="doc">Franchise.</param>
    /// <returns>The template and what to check before sharing it.</returns>
    public static TemplateExport Export(FranchiseDocument doc)
    {
        var warnings = new List<string>();
        var keys = new Dictionary<Guid, string>();
        var titles = new List<TemplateTitle>();
        foreach (var source in doc.Sources)
        {
            var name = string.IsNullOrWhiteSpace(source.Ref.Title) ? null : source.Ref.Title!.Trim();
            var key = Unique(Slug(name ?? source.Ref.Kind.ToString()), keys.Values);
            keys[source.Id] = key;
            var ids = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var provider in TemplateReader.Providers)
            {
                var value = source.Ref.ProviderIds.FirstOrDefault(p => string.Equals(p.Key, provider, StringComparison.OrdinalIgnoreCase)).Value?.Trim();
                if (TemplateReader.ValidId(provider, value)) { ids[provider] = value!; }
            }

            if (ids.Count == 0) { warnings.Add($"“{name ?? key}” has no TMDB, TVDB or IMDb ID, so other servers can only match it by hand."); }
            titles.Add(new TemplateTitle
            {
                Key = key,
                Kind = source.Ref.Kind.ToString().ToLowerInvariant(),
                Title = name is null ? null : Clip(name, DocumentValidator.MaxNameLength),
                Year = source.Ref.Year is >= 1800 and <= 2200 ? source.Ref.Year : null,
                Ids = ids
            });
        }

        var dropped = new HashSet<string>(StringComparer.Ordinal);
        var orders = doc.Views.Select((view, index) => new TemplateOrder
        {
            Name = view.Name,
            Presentation = view.Presentation == Presentation.Flat ? "flat" : "grouped",
            Ordering = view.Ordering == ViewOrdering.Chronological ? "chronological" : null,
            Hidden = view.Hidden && index > 0,
            Entries = view.Nodes.Select(n => Entry(view, n, keys, dropped)).OfType<TemplateEntry>().ToList()
        }).ToList();
        warnings.AddRange(dropped.Order(StringComparer.Ordinal));

        var template = new FranchiseTemplate { Format = FranchiseTemplate.FormatName, TemplateVersion = FranchiseTemplate.CurrentVersion, Name = doc.Name, Titles = titles, Orders = orders };
        if (TemplateReader.Validate(template) is { } problem) { throw Invalid($"This franchise cannot be saved as a template ({problem})."); }
        var size = Encoding.UTF8.GetByteCount(TemplateReader.Write(template));
        if (size > TemplateReader.MaxBytes)
        {
            throw Invalid($"This franchise is too large to save as a template: the file would be {size / 1024} KB, and a template can be at most {TemplateReader.MaxBytes / 1024 / 1024} MB. Date corrections and hidden episodes take the most room.");
        }

        return new TemplateExport(template, warnings);
    }

    private (TitleStatus Status, IReadOnlyList<MediaItem> Candidates) Match(TemplateTitle title, Func<Guid, bool> canSee)
    {
        if (title.Ids.Count == 0) { return (TitleStatus.Missing, []); }
        var result = _resolver.Resolve(MissingRef(title));
        var candidates = (result.Item is { } item ? [item] : result.Candidates).Where(c => canSee(c.Id)).DistinctBy(c => c.Id).ToList();
        return candidates.Count switch
        {
            0 => (TitleStatus.Missing, candidates),
            1 when result.Status == ResolutionStatus.Resolved => (TitleStatus.Found, candidates),
            _ => (TitleStatus.Ambiguous, candidates)
        };
    }

    private static MediaRef MissingRef(TemplateTitle title) => new()
    {
        Kind = KindOf(title.Kind),
        LastItemId = Guid.Empty,
        Path = null,
        ProviderIds = new Dictionary<string, string>(title.Ids, StringComparer.Ordinal),
        Title = title.Title,
        Year = title.Year
    };

    private static MediaKind KindOf(string kind) => kind switch { "series" => MediaKind.Series, "movie" => MediaKind.Movie, _ => MediaKind.Episode };

    private static bool SameIds(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b)
        => a.Count == b.Count && a.All(p => b.Any(q => string.Equals(p.Key, q.Key, StringComparison.OrdinalIgnoreCase) && string.Equals(p.Value.Trim(), q.Value.Trim(), StringComparison.OrdinalIgnoreCase)));

    private static TitleDependents Dependents(FranchiseTemplate t, string key)
    {
        int entries = 0, anchors = 0, dates = 0, hidden = 0;
        foreach (var e in t.Orders.SelectMany(o => o.Entries).SelectMany(e => e.Group is null ? [e] : e.Items ?? []))
        {
            if (e.Series == key || e.Season == key || e.Item == key)
            {
                entries++;
                dates += (e.Dates?.Count ?? 0) + (e.Date is null ? 0 : 1);
                hidden += e.HiddenEpisodes?.Count ?? 0;
            }
            else if (e.Anchor?.Series == key)
            {
                anchors++;
            }
        }

        return new TitleDependents(entries, anchors, dates, hidden);
    }

    private static FranchiseView View(TemplateOrder order, Guid id, string name, Dictionary<string, Guid> byKey)
    {
        var nodes = new List<ViewNode>();
        var sections = new List<SectionOverride>();
        var entries = new List<EntryOverride>();
        foreach (var entry in order.Entries)
        {
            if (entry.Group is not null)
            {
                var children = (entry.Items ?? []).Select(c => Item(c, byKey, sections, entries)).OfType<ItemNode>().ToList();
                if (children.Count == 0 && entry.Items is { Count: > 0 }) { continue; } // every member left out
                var group = new GroupNode { Id = Guid.NewGuid(), Name = entry.Group.Trim(), Kind = GroupKindOf(entry.Kind), Children = children };
                if (entry.Hidden) { sections.Add(new SectionOverride { Key = new SectionKey(group.Id, null), Hidden = true }); }
                nodes.Add(group);
            }
            else if (entry.Item is not null)
            {
                if (Item(entry, byKey, sections, entries) is { } item) { nodes.Add(item); }
            }
            else if (byKey.TryGetValue(entry.Series ?? entry.Season!, out var source))
            {
                var nodeId = Guid.NewGuid();
                if (entry.Series is not null)
                {
                    nodes.Add(new SeriesNode { Id = nodeId, SourceId = source });
                    var seasons = new SortedSet<int>((entry.SeasonNames ?? new Dictionary<string, string>()).Keys.Select(k => int.Parse(k, CultureInfo.InvariantCulture)).Concat(entry.HiddenSeasons ?? []));
                    foreach (var season in seasons)
                    {
                        var label = entry.SeasonNames?.FirstOrDefault(p => int.Parse(p.Key, CultureInfo.InvariantCulture) == season).Value?.Trim();
                        sections.Add(new SectionOverride { Key = new SectionKey(nodeId, season), DisplayName = label, Hidden = entry.HiddenSeasons?.Contains(season) == true });
                    }

                    if (entry.Hidden) { sections.Add(new SectionOverride { Key = new SectionKey(nodeId, null), Hidden = true }); }
                }
                else
                {
                    nodes.Add(new SeasonNode { Id = nodeId, SourceId = source, SeasonNumber = entry.Number!.Value, FirstEpisode = entry.First, LastEpisode = entry.Last });
                    if (entry.Name is not null || entry.Hidden) { sections.Add(new SectionOverride { Key = new SectionKey(nodeId, null), DisplayName = entry.Name?.Trim(), Hidden = entry.Hidden }); }
                }

                var hidden = (entry.HiddenEpisodes ?? []).Select(e => (e.Season, e.Episode)).ToHashSet();
                foreach (var date in entry.Dates ?? [])
                {
                    TemplateReader.TryDate(date.Date, out var when);
                    entries.Add(new EntryOverride { Key = new EntryKey(nodeId, date.Season, date.Episode), Date = when, Hidden = hidden.Remove((date.Season, date.Episode)) });
                }

                entries.AddRange(hidden.Select(e => new EntryOverride { Key = new EntryKey(nodeId, e.Season, e.Episode), Hidden = true }));
            }
        }

        return new FranchiseView
        {
            Id = id,
            Name = name,
            Presentation = order.Presentation == "flat" ? Presentation.Flat : Presentation.Grouped,
            Ordering = order.Ordering == "chronological" ? ViewOrdering.Chronological : ViewOrdering.Manual,
            Nodes = nodes,
            SectionOverrides = sections,
            EntryOverrides = entries
        };
    }

    private static ItemNode? Item(TemplateEntry entry, Dictionary<string, Guid> byKey, List<SectionOverride> sections, List<EntryOverride> entries)
    {
        if (!byKey.TryGetValue(entry.Item!, out var source)) { return null; }
        var anchor = entry.Anchor is { } a && byKey.TryGetValue(a.Series, out var series)
            ? new EpisodeAnchor(series, a.Season, a.Episode, a.Placement == "before" ? AnchorPlacement.Before : AnchorPlacement.After)
            : null;
        var node = new ItemNode { Id = Guid.NewGuid(), SourceId = source, Category = CategoryOf(entry.Category), Anchor = anchor };
        if (entry.Name is not null || entry.Hidden) { sections.Add(new SectionOverride { Key = new SectionKey(node.Id, null), DisplayName = entry.Name?.Trim(), Hidden = entry.Hidden }); }
        if (entry.Date is not null && TemplateReader.TryDate(entry.Date, out var when)) { entries.Add(new EntryOverride { Key = new EntryKey(node.Id, null, null), Date = when }); }
        return node;
    }

    private static TemplateEntry? Entry(FranchiseView view, ViewNode node, Dictionary<Guid, string> keys, HashSet<string> dropped)
    {
        var own = view.SectionOverrides.FirstOrDefault(o => o.Key.NodeId == node.Id && o.Key.SeasonNumber is null);
        if (own is { DisplayNumber: not null } || own is { Position: not null } || view.SectionOverrides.Any(o => o.Key.NodeId == node.Id && (o.DisplayNumber is not null || o.Position is not null)))
        {
            dropped.Add("Section numbers and positions are not part of templates; sections keep their natural number and place.");
        }

        var overrides = view.EntryOverrides.Where(e => e.Key.NodeId == node.Id).ToList();
        List<TemplateEpisodeDate>? Dates() => overrides.Where(e => e.Date is not null && e.Key.Season is not null)
            .Select(e => new TemplateEpisodeDate { Season = e.Key.Season!.Value, Episode = e.Key.Episode ?? 0, Date = e.Date!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) })
            .ToList() is { Count: > 0 } d ? d : null;
        List<TemplateEpisode>? Hidden() => overrides.Where(e => e.Hidden && e.Key.Season is not null)
            .Select(e => new TemplateEpisode { Season = e.Key.Season!.Value, Episode = e.Key.Episode ?? 0 })
            .ToList() is { Count: > 0 } h ? h : null;

        switch (node)
        {
            case SeriesNode s:
                var perSeason = view.SectionOverrides.Where(o => o.Key.NodeId == node.Id && o.Key.SeasonNumber is not null).ToList();
                var names = perSeason.Where(o => !string.IsNullOrWhiteSpace(o.DisplayName)).ToDictionary(o => o.Key.SeasonNumber!.Value.ToString(CultureInfo.InvariantCulture), o => o.DisplayName!.Trim());
                var hiddenSeasons = perSeason.Where(o => o.Hidden).Select(o => o.Key.SeasonNumber!.Value).ToList();
                return new TemplateEntry
                {
                    Series = keys[s.SourceId],
                    SeasonNames = names.Count > 0 ? names : null,
                    HiddenSeasons = hiddenSeasons.Count > 0 ? hiddenSeasons : null,
                    Hidden = own?.Hidden == true,
                    Dates = Dates(),
                    HiddenEpisodes = Hidden()
                };
            case SeasonNode s:
                // A date or hidden episode of another season cannot belong to a season entry in a template.
                if (overrides.Any(e => e.Key.Season != s.SeasonNumber)) { dropped.Add("Date corrections and hidden episodes outside a season entry's own season were left out."); overrides = overrides.Where(e => e.Key.Season == s.SeasonNumber).ToList(); }
                return new TemplateEntry
                {
                    Season = keys[s.SourceId],
                    Number = s.SeasonNumber,
                    First = s.FirstEpisode,
                    Last = s.LastEpisode,
                    Name = string.IsNullOrWhiteSpace(own?.DisplayName) ? null : own!.DisplayName!.Trim(),
                    Hidden = own?.Hidden == true,
                    Dates = Dates(),
                    HiddenEpisodes = Hidden()
                };
            case ItemNode i:
                return ItemEntry(view, i, keys);
            case GroupNode g:
                if (!string.IsNullOrWhiteSpace(own?.DisplayName) && own!.DisplayName != g.Name) { dropped.Add("A group's display name is saved as the group's name."); }
                return new TemplateEntry
                {
                    Group = string.IsNullOrWhiteSpace(own?.DisplayName) ? g.Name : own!.DisplayName!.Trim(),
                    Kind = g.Kind == GroupKind.VirtualSeason ? "virtualSeason" : g.Kind.ToString().ToLowerInvariant(),
                    Items = g.Children.Select(c => ItemEntry(view, c, keys)).ToList(),
                    Hidden = own?.Hidden == true
                };
            default:
                return null;
        }
    }

    private static TemplateEntry ItemEntry(FranchiseView view, ItemNode node, Dictionary<Guid, string> keys)
    {
        var own = view.SectionOverrides.FirstOrDefault(o => o.Key.NodeId == node.Id && o.Key.SeasonNumber is null);
        var date = view.EntryOverrides.FirstOrDefault(e => e.Key.NodeId == node.Id && e.Key.Season is null && e.Date is not null)?.Date;
        return new TemplateEntry
        {
            Item = keys[node.SourceId],
            Category = node.Category.ToString().ToLowerInvariant(),
            Anchor = node.Anchor is { } a && keys.TryGetValue(a.SourceId, out var series)
                ? new TemplateAnchor { Series = series, Season = a.Season, Episode = a.Episode, Placement = a.Placement == AnchorPlacement.Before ? "before" : null }
                : null,
            Name = string.IsNullOrWhiteSpace(own?.DisplayName) ? null : own!.DisplayName!.Trim(),
            Hidden = own?.Hidden == true,
            Date = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
    }

    private static EntryCategory CategoryOf(string? category) => category switch
    {
        "movie" => EntryCategory.Movie,
        "special" => EntryCategory.Special,
        "ova" => EntryCategory.Ova,
        "short" => EntryCategory.Short,
        "featurette" => EntryCategory.Featurette,
        _ => EntryCategory.Other
    };

    private static GroupKind GroupKindOf(string? kind) => kind switch
    {
        "arc" => GroupKind.Arc,
        "era" => GroupKind.Era,
        "virtualSeason" => GroupKind.VirtualSeason,
        _ => GroupKind.Category
    };

    private static string Unclashed(string name, List<string> taken)
    {
        bool Taken(string n) => taken.Any(x => string.Equals(x.Trim(), n.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) { return name; }
        for (var i = 1; ; i++)
        {
            var suffix = i == 1 ? " (template)" : $" (template {i})";
            var candidate = Clip(name, DocumentValidator.MaxNameLength - suffix.Length) + suffix;
            if (!Taken(candidate)) { return candidate; }
        }
    }

    private static string Slug(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') { builder.Append(c); }
            else if (builder.Length > 0 && builder[^1] != '-' && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) { builder.Append('-'); }
        }

        var slug = builder.ToString().Trim('-');
        slug = slug.Length > 32 ? slug[..32].TrimEnd('-') : slug;
        return slug.Length == 0 ? "title" : slug;
    }

    private static string Unique(string key, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.Ordinal);
        if (!used.Contains(key)) { return key; }
        for (var i = 2; ; i++)
        {
            var candidate = $"{key}-{i}";
            if (!used.Contains(candidate)) { return candidate; }
        }
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd();

    private static FranchiseException Invalid(string message) => new(FranchiseError.Invalid, message);
}
