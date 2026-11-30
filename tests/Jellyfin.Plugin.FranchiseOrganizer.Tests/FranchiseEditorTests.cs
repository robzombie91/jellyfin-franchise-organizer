using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

public sealed class FranchiseEditorTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private static SourceInput Keep(FranchiseSource source) => new(source.Id, null);

    /// <summary>F-0.</summary>
    [Fact]
    public void EditsKeepViewsAndDropOnlyOverridesOfRemovedSources()
    {
        var draft = _w.Draft("Dragon Ball", _w.Series("Kai", "1"), _w.Series("Super", "2"));
        var view = draft.Views[0];
        var kept = new SectionOverride { Key = new SectionKey(view.Nodes[0].Id, 2), DisplayName = "Frieza" };
        var dropped = new SectionOverride { Key = new SectionKey(view.Nodes[1].Id, 1), Hidden = true };
        draft = draft with { Views = [view with { Presentation = Presentation.Flat, SectionOverrides = [kept, dropped] }] };
        var added = _w.Series("GT", "3");

        var edited = _w.Editor.Apply(draft, "Dragon Ball", [Keep(draft.Sources[0]), new SourceInput(null, added.Id)], _ => true);

        var result = edited.Views[0];
        Assert.Equal(view.Id, result.Id);
        Assert.Equal(Presentation.Flat, result.Presentation);
        Assert.Equal([kept], result.SectionOverrides);
        Assert.Equal(view.Nodes[0], result.Nodes[0]);
        Assert.Equal(edited.Sources[1].Id, Assert.IsType<SeriesNode>(result.Nodes[1]).SourceId);
        Assert.Null(DocumentValidator.Validate(edited with { Revision = 1 }, edited.Id));
    }

    [Fact]
    public void RepointingKeepsTheSourceIdAndOverrides()
    {
        var draft = _w.Draft("Dragon Ball", _w.Series("Kai", "1"));
        var replacement = _w.Series("Kai remaster", "9");

        var edited = _w.Editor.Apply(draft, "Dragon Ball", [new SourceInput(draft.Sources[0].Id, replacement.Id)], _ => true);

        Assert.Equal(draft.Sources[0].Id, edited.Sources[0].Id);
        Assert.Equal(replacement.Id, edited.Sources[0].Ref.LastItemId);
        Assert.Equal(draft.Views[0].Nodes, edited.Views[0].Nodes);
    }

    [Fact]
    public void MissingSourceCanBeKept()
    {
        var draft = _w.Draft("Dragon Ball", _w.Series("Kai", "1"));
        _w.Library.Items.Clear();
        var edited = _w.Editor.Apply(draft, "New name", [Keep(draft.Sources[0])], _ => true);
        Assert.Equal(draft.Sources, edited.Sources);
    }

    [Fact]
    public void HiddenAbsentAndNonSeriesItemsAreRefusedAlike()
    {
        var hidden = _w.Series("Hidden", "1");
        var movie = _w.Library.Add("Movie", MediaKind.Movie);

        string Message(Guid id, bool visible) => Assert.Throws<FranchiseException>(
            () => _w.Editor.Apply(FranchiseEditor.Empty(), "x", [new SourceInput(null, id)], _ => visible)).Message.Replace(id.ToString("N"), "?");

        var expected = Message(hidden.Id, false);
        Assert.Equal(expected, Message(Guid.NewGuid(), true));
        Assert.Equal(expected, Message(movie.Id, true));
    }

    [Fact]
    public void RejectsBadRequests()
    {
        var kai = _w.Series("Kai", "1");
        var one = new SourceInput(null, kai.Id);
        void Refused(string? name, IReadOnlyList<SourceInput?>? inputs)
            => Assert.Equal(FranchiseError.Invalid, Assert.Throws<FranchiseException>(() => _w.Editor.Apply(FranchiseEditor.Empty(), name, inputs, _ => true)).Error);

        Refused(" ", [one]);
        Refused(new string('x', 201), [one]);
        Refused("x", null);
        Refused("x", []);
        Refused("x", [null]);
        Refused("x", [one, one]);
        Refused("x", [new SourceInput(Guid.NewGuid(), kai.Id)]);
        Refused("x", [new SourceInput(null, null)]);
    }
}
