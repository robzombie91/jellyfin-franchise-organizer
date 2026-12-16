using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;

namespace Jellyfin.Plugin.FranchiseOrganizer.Views;

/// <summary>
/// What an administrator should know about a document before saving it: blocking errors and non-blocking warnings. It reads the same engine
/// context the live franchise uses (anchors, hosts, duplicates, seasons), so a warning here describes what users would really get.
/// Nothing is changed or discarded: a problem is reported, never repaired.
/// </summary>
public sealed class DraftDiagnostics
{
    private readonly ViewBrowser _browser;
    private readonly ReferenceResolver _resolver;
    private readonly IUserLibrary _library;

    /// <summary>Initializes a new instance of the <see cref="DraftDiagnostics"/> class.</summary>
    /// <param name="browser">Browser (for the engine context).</param>
    /// <param name="resolver">Resolver.</param>
    /// <param name="library">User-scoped library.</param>
    public DraftDiagnostics(ViewBrowser browser, ReferenceResolver resolver, IUserLibrary library)
    {
        _browser = browser;
        _resolver = resolver;
        _library = library;
    }

    /// <summary>Analyses a document as one administrator sees it.</summary>
    /// <param name="user">The administrator, or null for an API key (checks that need a user's library are then skipped).</param>
    /// <param name="doc">Document.</param>
    /// <returns>Warnings (errors of the document's structure are reported by the caller from the validator).</returns>
    public IReadOnlyList<DraftProblem> Analyze(Guid? user, FranchiseDocument doc)
    {
        var problems = new List<DraftProblem>();
        var sources = doc.Sources.ToDictionary(s => s.Id);
        var resolved = doc.Sources.ToDictionary(s => s.Id, s => _resolver.Resolve(s.Ref));
        string Title(Guid sourceId) => sources.TryGetValue(sourceId, out var s) ? (resolved[sourceId].Item?.Name ?? s.Ref.Title ?? "an item") : "an item";

        foreach (var view in doc.Views)
        {
            if (view.Nodes.Count == 0)
            {
                problems.Add(new DraftProblem("warning", "ViewEmpty", $"“{view.Name}” has no entries, so users see nothing in it.", view.Id));
                continue;
            }

            var ctx = user is { } u ? _browser.ContextFor(u, doc, view) : null;
            foreach (var node in view.All())
            {
                if (node is GroupNode group)
                {
                    if (group.Children.Count == 0) { problems.Add(new DraftProblem("warning", "GroupEmpty", $"The group “{group.Name}” is empty.", view.Id, node.Id)); }
                    continue;
                }

                if (ViewNodes.SourceOf(node) is { } sourceId)
                {
                    var r = resolved[sourceId];
                    if (r.Item is null)
                    {
                        problems.Add(new DraftProblem("warning", "SourceMissing", r.Status == ResolutionStatus.Ambiguous
                            ? $"“{Title(sourceId)}” matches more than one library item and needs approval."
                            : $"“{Title(sourceId)}” is not in the library right now; users do not see it until it returns.", view.Id, node.Id));
                    }
                    else if (user is { } viewer && !_library.CanSee(viewer, r.Item.Id))
                    {
                        problems.Add(new DraftProblem("warning", "ItemInaccessible", $"“{r.Item.Name}” is not visible to your account, so this preview cannot show it.", view.Id, node.Id));
                    }

                    if (node is SeasonNode season && ctx is not null && r.Item is { } seriesItem && _library.CanSee(user!.Value, seriesItem.Id) && !ctx.SeasonExists(seriesItem.Id, season.SeasonNumber))
                    {
                        problems.Add(new DraftProblem("warning", "SeasonMissing", $"{Title(sourceId)} has no season {season.SeasonNumber} in the library.", view.Id, node.Id));
                    }
                    else if (node is SeasonNode { IsRanged: true } ranged && ctx is not null && r.Item is { } rangedSeries && _library.CanSee(user!.Value, rangedSeries.Id)
                        && !ctx.Series(rangedSeries.Id).Episodes.Any(e => ctx.SeasonKeyOf(rangedSeries.Id, e) == ranged.SeasonNumber && ranged.Includes(e.Episode)))
                    {
                        problems.Add(new DraftProblem("warning", "RangeEmpty", $"{Title(sourceId)} season {ranged.SeasonNumber} has no episodes in the range {ViewBrowser.RangeLabel(ranged)!.ToLowerInvariant()}, so this entry shows nothing.", view.Id, node.Id));
                    }
                }

                if (node is ItemNode item)
                {
                    if (ctx is not null && ctx.IsDuplicate(item))
                    {
                        problems.Add(new DraftProblem("warning", "DuplicateEntry", $"“{Title(item.SourceId)}” is listed more than once in this order; only the first is shown.", view.Id, node.Id));
                    }

                    if (item.Anchor is { } anchor)
                    {
                        Anchor(problems, view, ctx, item, anchor, Title(item.SourceId), Title(anchor.SourceId), resolved.GetValueOrDefault(anchor.SourceId), user);
                    }
                }
            }

            var tied = view.SectionOverrides.Where(o => o.Position is not null && !o.Hidden).GroupBy(o => o.Position).Where(g => g.Count() > 1).ToList();
            foreach (var tie in tied)
            {
                problems.Add(new DraftProblem("warning", "PositionTie", $"{tie.Count()} sections of “{view.Name}” are given the same position ({tie.Key}); their order falls back to the order of the entries.", view.Id));
            }

            var unnumbered = view.SectionOverrides.Count(o => o.Key.SeasonNumber < 0) + view.EntryOverrides.Count(o => o.Key.Season < 0);
            if (unnumbered > 0)
            {
                problems.Add(new DraftProblem("warning", "UnnumberedSeason", $"“{view.Name}” has {unnumbered} setting(s) for unnumbered seasons. Their place in Jellyfin's season order can change; they can be cleared here but not created.", view.Id));
            }
        }

        var unresolved = doc.Sources.Count(s => resolved[s.Id].Item is null);
        if (unresolved > 0 && problems.All(p => p.Code != "SourceMissing")) { problems.Add(new DraftProblem("warning", "SourceMissing", $"{unresolved} source(s) of this franchise are missing or need approval.")); }
        return problems;
    }

    private void Anchor(List<DraftProblem> problems, FranchiseView view, ViewContext? ctx, ItemNode item, EpisodeAnchor anchor, string name, string seriesName, ResolveResult? series, Guid? user)
    {
        var where = $"{seriesName} season {anchor.Season}, episode {anchor.Episode}";
        if (anchor.Season < 0)
        {
            problems.Add(new DraftProblem("warning", "AnchorUnnumberedSeason", $"“{name}” is placed by an unnumbered season of {seriesName}; that reference can move when seasons change.", view.Id, item.Id));
        }

        if (series?.Item is null)
        {
            problems.Add(new DraftProblem("warning", "AnchorSourceMissing", $"“{name}” is placed after/before {where}, but {seriesName} is not in the library; it keeps its own place.", view.Id, item.Id));
            return;
        }

        if (ctx is null || user is null || !_library.CanSee(user.Value, series.Item.Id)) { return; }
        if (!ctx.SeasonExists(series.Item.Id, anchor.Season))
        {
            problems.Add(new DraftProblem("warning", "AnchorSeasonMissing", $"“{name}” is placed at {where}, but that season is not in the library; it keeps its own place.", view.Id, item.Id));
            return;
        }

        if (!ctx.IsHosted(item))
        {
            problems.Add(new DraftProblem("warning", "AnchorHostNotInView", $"“{name}” is placed at {where}, but this order does not show that season (or hides it), so the item keeps its own place. Add the season or series to this order.", view.Id, item.Id));
            return;
        }

        var (episodes, keys) = ctx.Series(series.Item.Id);
        var exists = episodes.Any(e => e.Episode == anchor.Episode && ((keys.TryGetValue(e.SeasonId, out var k) ? k : e.Season ?? -1) == anchor.Season));
        if (!exists)
        {
            problems.Add(new DraftProblem("warning", "AnchorEpisodeMissing", $"Episode {anchor.Episode} of {seriesName} season {anchor.Season} is not in the library; “{name}” still sits by number among the episodes that are.", view.Id, item.Id));
        }
    }
}
