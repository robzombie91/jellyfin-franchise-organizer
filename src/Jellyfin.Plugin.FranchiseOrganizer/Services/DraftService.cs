using Jellyfin.Plugin.FranchiseOrganizer.Model;

namespace Jellyfin.Plugin.FranchiseOrganizer.Services;

/// <summary>
/// One step of an administrator's draft. A draft is an ordered list of these, applied to the stored document with the same
/// editor functions the single-edit routes use, so a draft can never express anything the document model does not.
/// Only the fields an operation needs are read (see <see cref="DraftService.ApplyOne"/>).
/// </summary>
public sealed record DraftOperation
{
    /// <summary>Gets the operation: addNode, removeNode, moveNode, updateNode, setOverride, setEntryOverride, setAnchor, clearAnchor, setEpisodeRange, createView, updateView, deleteView or setDefaultView.</summary>
    public string? Op { get; init; }

    /// <summary>Gets the view the operation applies to (for createView, the ID the new view gets).</summary>
    public Guid? ViewId { get; init; }

    /// <summary>Gets the entry the operation applies to (for addNode, the ID the new entry gets).</summary>
    public Guid? NodeId { get; init; }

    /// <summary>Gets the kind of entry to add: series, season, item or group.</summary>
    public string? Type { get; init; }

    /// <summary>Gets the library item to add.</summary>
    public Guid? ItemId { get; init; }

    /// <summary>Gets the season (addNode for a season entry; setOverride for a section of a series).</summary>
    public int? SeasonNumber { get; init; }

    /// <summary>Gets the first episode of a season entry's range (addNode for a season entry; setEpisodeRange). Null from the start of the season.</summary>
    public int? FirstEpisode { get; init; }

    /// <summary>Gets the last episode of a season entry's range (addNode for a season entry; setEpisodeRange). Null to the end of the season.</summary>
    public int? LastEpisode { get; init; }

    /// <summary>Gets the label of an item entry.</summary>
    public EntryCategory? Category { get; init; }

    /// <summary>Gets a name (a group; a view; a section's virtual name is <see cref="DisplayName"/>).</summary>
    public string? Name { get; init; }

    /// <summary>Gets the kind of a group.</summary>
    public GroupKind? GroupKind { get; init; }

    /// <summary>Gets the group an item is added or moved to; null for the top level.</summary>
    public Guid? ParentGroupId { get; init; }

    /// <summary>Gets the position in the parent; null for the end.</summary>
    public int? Index { get; init; }

    /// <summary>Gets the series an item is anchored to when it is added.</summary>
    public Guid? AnchorSeriesItemId { get; init; }

    /// <summary>Gets the season of that anchor.</summary>
    public int? AnchorSeason { get; init; }

    /// <summary>Gets the episode of that anchor.</summary>
    public int? AnchorEpisode { get; init; }

    /// <summary>Gets the side of that anchor.</summary>
    public AnchorPlacement? AnchorPlacement { get; init; }

    /// <summary>Gets the series of a setAnchor.</summary>
    public Guid? SeriesItemId { get; init; }

    /// <summary>Gets the season of a setAnchor or of an entry override.</summary>
    public int? Season { get; init; }

    /// <summary>Gets the episode of a setAnchor or of an entry override.</summary>
    public int? Episode { get; init; }

    /// <summary>Gets the side of a setAnchor.</summary>
    public AnchorPlacement? Placement { get; init; }

    /// <summary>Gets the virtual name of a section.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Gets the virtual number of a section.</summary>
    public int? DisplayNumber { get; init; }

    /// <summary>Gets the sort position of a section.</summary>
    public double? Position { get; init; }

    /// <summary>Gets a value indicating whether a section or an entry is hidden.</summary>
    public bool? Hidden { get; init; }

    /// <summary>Gets the sort date of an entry override.</summary>
    public DateTime? Date { get; init; }

    /// <summary>Gets the view a new view is copied from.</summary>
    public Guid? CopyFromViewId { get; init; }

    /// <summary>Gets a view's default presentation.</summary>
    public Presentation? Presentation { get; init; }

    /// <summary>Gets a view's default timeline ordering.</summary>
    public ViewOrdering? Ordering { get; init; }
}

/// <summary>A reason a draft cannot be saved, or something worth a look.</summary>
/// <param name="Severity">error (blocks Save) or warning.</param>
/// <param name="Code">Stable identifier.</param>
/// <param name="Message">What is wrong, in words.</param>
/// <param name="ViewId">The view it concerns.</param>
/// <param name="NodeId">The entry it concerns.</param>
public sealed record DraftProblem(string Severity, string Code, string Message, Guid? ViewId = null, Guid? NodeId = null);

/// <summary>An operation that could not be applied.</summary>
/// <param name="Index">Position in the draft (0-based).</param>
/// <param name="Op">The operation.</param>
/// <param name="Message">Why.</param>
public sealed record DraftFailure(int Index, string Op, string Message);

/// <summary>The outcome of applying a draft in memory.</summary>
/// <param name="Document">The document after the operations that applied.</param>
/// <param name="Failures">The operations that did not.</param>
/// <param name="Invalid">What makes the resulting document invalid (a structural limit or rule), or null.</param>
public sealed record DraftApplied(FranchiseDocument Document, IReadOnlyList<DraftFailure> Failures, string? Invalid);

/// <summary>Applies a draft to a document. Nothing here touches Jellyfin, media or metadata; the result is a new document in memory.</summary>
public sealed class DraftService
{
    /// <summary>Most operations one draft may hold.</summary>
    public const int MaxOperations = 1000;

    private readonly ViewEditor _editor;

    /// <summary>Initializes a new instance of the <see cref="DraftService"/> class.</summary>
    /// <param name="editor">The editor whose functions every operation uses.</param>
    public DraftService(ViewEditor editor)
    {
        _editor = editor;
    }

    /// <summary>Applies the operations in order. Stops at the first one that cannot be applied, or skips it when asked to (to report all that would not apply).</summary>
    /// <param name="doc">The stored document.</param>
    /// <param name="operations">The draft.</param>
    /// <param name="canSee">Whether the caller may reference a library item.</param>
    /// <param name="skipInvalid">Skip operations that fail instead of stopping.</param>
    /// <returns>The result.</returns>
    public DraftApplied Apply(FranchiseDocument doc, IReadOnlyList<DraftOperation> operations, Func<Guid, bool> canSee, bool skipInvalid)
    {
        if (operations.Count > MaxOperations) { throw new FranchiseException(FranchiseError.Invalid, $"A draft holds at most {MaxOperations} operations; save, then continue."); }
        var failures = new List<DraftFailure>();
        for (var i = 0; i < operations.Count; i++)
        {
            var op = operations[i] ?? throw new FranchiseException(FranchiseError.Invalid, $"Operation {i + 1} is empty.");
            try
            {
                doc = ApplyOne(doc, op, canSee);
            }
            catch (FranchiseException ex) when (ex.Error is FranchiseError.Invalid or FranchiseError.NotFound)
            {
                failures.Add(new DraftFailure(i, op.Op ?? string.Empty, ex.Message));
                if (!skipInvalid) { break; }
            }
        }

        return new DraftApplied(doc, failures, DocumentValidator.Validate(doc, doc.Id));
    }

    /// <summary>Applies one operation.</summary>
    /// <param name="doc">Document.</param>
    /// <param name="op">Operation.</param>
    /// <param name="canSee">Whether the caller may reference a library item.</param>
    /// <returns>The changed document.</returns>
    public FranchiseDocument ApplyOne(FranchiseDocument doc, DraftOperation op, Func<Guid, bool> canSee)
    {
        Guid View() => op.ViewId ?? throw Invalid("This operation needs a view.");
        Guid Node() => op.NodeId ?? throw Invalid("This operation needs an entry.");
        switch (op.Op?.ToLowerInvariant())
        {
            case "addnode":
                return _editor.AddNode(doc, View(), new AddNodeRequest(op.Type, op.ItemId, op.SeasonNumber, op.Category, op.Name, op.GroupKind, op.ParentGroupId, op.Index,
                    op.AnchorSeriesItemId, op.AnchorSeason, op.AnchorEpisode, op.AnchorPlacement, op.NodeId, op.FirstEpisode, op.LastEpisode), canSee);
            case "removenode":
                return _editor.RemoveNode(doc, View(), Node());
            case "movenode":
                return _editor.MoveNode(doc, View(), Node(), new MoveNodeRequest(op.ParentGroupId, op.Index));
            case "updatenode":
                return _editor.UpdateNode(doc, View(), Node(), new UpdateNodeRequest(op.Category, op.Name, op.GroupKind));
            case "setoverride":
                return _editor.SetOverride(doc, View(), new SetOverrideRequest(Node(), op.SeasonNumber, op.DisplayName, op.DisplayNumber, op.Position, op.Hidden));
            case "setentryoverride":
                return _editor.SetEntryOverride(doc, View(), new SetEntryOverrideRequest(Node(), op.Season, op.Episode, op.Date, op.Hidden));
            case "setanchor":
                return _editor.SetAnchor(doc, View(), Node(), new SetAnchorRequest(op.SeriesItemId ?? throw Invalid("An anchor needs a series."), op.Season ?? throw Invalid("An anchor needs a season."),
                    op.Episode ?? throw Invalid("An anchor needs an episode."), op.Placement), canSee);
            case "clearanchor":
                return _editor.ClearAnchor(doc, View(), Node());
            case "setepisoderange":
                return _editor.SetEpisodeRange(doc, View(), Node(), new SetEpisodeRangeRequest(op.FirstEpisode, op.LastEpisode));
            case "createview":
                return _editor.CreateView(doc, new CreateViewRequest(op.Name, op.Presentation, op.CopyFromViewId, op.Ordering, op.ViewId));
            case "updateview":
                return _editor.UpdateView(doc, View(), new UpdateViewRequest(op.Name, op.Presentation, op.Ordering, op.Hidden));
            case "deleteview":
                return _editor.DeleteView(doc, View());
            case "setdefaultview":
                return _editor.SetDefaultView(doc, View());
            default:
                throw Invalid($"Unknown operation \"{op.Op}\".");
        }
    }

    private static FranchiseException Invalid(string message) => new(FranchiseError.Invalid, message);
}
