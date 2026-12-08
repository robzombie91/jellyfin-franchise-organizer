using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.2.1 (0.6.1.0): layout (list or grid) per viewing mode and the inline browser's entry per mode, kept in the existing per-user preference store.</summary>
public sealed class Phase921Tests : IDisposable
{
    private readonly World _w = new();
    private readonly UserPreferenceStore _prefs;
    private static Dictionary<string, string> L(params (string Mode, string Layout)[] x) => x.ToDictionary(p => p.Mode, p => p.Layout);

    public Phase921Tests() => _prefs = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance);

    public void Dispose() => _w.Dispose();

    private PreferenceWrite Put(Guid user, Guid franchise, Guid? view = null, string? mode = null, Dictionary<string, string>? layouts = null, Dictionary<string, string>? entries = null) =>
        _prefs.Set(user, franchise, view, mode, _prefs.State(user, franchise).Rev, DateTime.UtcNow, layouts, entries);

    private string FileOf(Guid user) => System.IO.File.ReadAllText(Path.Combine(_w.Root, "preferences", user.ToString("N") + ".json"));

    [Fact]
    public void LayoutsAreRememberedPerModeUserAndFranchiseAndMergeWithWhatIsSaved()
    {
        var (a, b, f1, f2, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Put(a, f1, v, "manual");
        Put(a, f1, layouts: L(("manual", "grid")));
        Put(a, f1, layouts: L(("flat", "list")));
        Put(a, f1, layouts: L(("manual", "list")));           // the newest value of a mode wins
        Put(a, f2, layouts: L(("manual", "grid")));
        Put(b, f1, layouts: L(("chronological", "grid")));

        var s = _prefs.Get(a, f1)!;
        Assert.Equal((v, "manual"), (s.ViewId, s.Mode));        // order and mode are kept by a layout-only save
        Assert.Equal("list", s.Layouts!["manual"]);
        Assert.Equal("list", s.Layouts["flat"]);
        Assert.Equal("grid", _prefs.Get(a, f2)!.Layouts!["manual"]);
        Assert.Equal("grid", _prefs.Get(b, f1)!.Layouts!["chronological"]);
        Assert.False(_prefs.Get(b, f1)!.Layouts!.ContainsKey("manual"));
        Assert.Null(_prefs.Get(b, f2));
        var again = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance);   // a server restart
        Assert.Equal("list", again.Get(a, f1)!.Layouts!["flat"]);
        Assert.Equal(v, again.Get(a, f1)!.ViewId);
    }

    [Fact]
    public void TheInlineBrowsersEntryIsRememberedPerModeAndSurvivesARestart()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Put(u, f, entries: L(("flat", "0a1b:2")));
        Put(u, f, entries: L(("grouped", "0a1b:")));
        Put(u, f, layouts: L(("flat", "list")));
        var again = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance);
        var s = again.Get(u, f)!;
        Assert.Equal("0a1b:2", s.Entries!["flat"]);
        Assert.Equal("0a1b:", s.Entries["grouped"]);
        Assert.Equal("list", s.Layouts!["flat"]);
    }

    [Fact]
    public void ARevisionBasedWriteStillRefusesStaleLayoutAndEntryChanges()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        var first = Put(u, f, layouts: L(("manual", "grid")));
        Assert.True(first.Applied);
        var stale = _prefs.Set(u, f, null, null, 0, DateTime.UtcNow, L(("manual", "list")), L(("flat", "x:1")));   // based on revision 0: someone chose since
        Assert.False(stale.Applied);
        Assert.Equal("grid", stale.Current.Layouts!["manual"]);
        Assert.Null(stale.Current.Entries);
        Assert.Equal(first.Current.Rev, _prefs.State(u, f).Rev);
        Assert.Equal("grid", _prefs.Get(u, f)!.Layouts!["manual"]);
    }

    [Fact]
    public void AnUnchangedLayoutChangesNothingAndKeepsTheRevision()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        var one = Put(u, f, layouts: L(("manual", "grid")));
        var again = Put(u, f, layouts: L(("manual", "grid")));
        Assert.True(again.Applied);
        Assert.Equal(one.Current.Rev, again.Current.Rev);
        Assert.Equal(one.Current.Rev + 1, Put(u, f, layouts: L(("manual", "list"))).Current.Rev);
    }

    [Fact]
    public void ResetForgetsLayoutsAndEntriesToo_AndKeepsTheRevisionSoALateRequestCannotBringThemBack()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Put(u, f, layouts: L(("manual", "grid")), entries: L(("flat", "k:1")));
        var before = _prefs.State(u, f);
        var cleared = _prefs.Clear(u, f, before.Rev, DateTime.UtcNow);
        Assert.True(cleared.Applied);
        Assert.Null(_prefs.Get(u, f));
        Assert.Null(cleared.Current.Layouts);
        Assert.Null(cleared.Current.Entries);
        Assert.Equal(before.Rev + 1, _prefs.State(u, f).Rev);
        Assert.False(_prefs.Set(u, f, null, null, before.Rev, DateTime.UtcNow, L(("manual", "list"))).Applied);   // the delayed write from before the reset
        Assert.Null(_prefs.Get(u, f));
    }

    [Fact]
    public void CarouselIsAValidLayoutInEveryModeAndStaysSeparatePerMode()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Put(u, f, layouts: L(("manual", "carousel"), ("flat", "list")));
        Put(u, f, layouts: L(("chronological", "carousel")));
        var s = _prefs.Get(u, f)!;
        Assert.Equal("carousel", s.Layouts!["manual"]);
        Assert.Equal("list", s.Layouts["flat"]);
        Assert.Equal("carousel", s.Layouts["chronological"]);
    }

    [Fact]
    public void TheInlineLayoutIsRememberedApartFromTheTimelineLayout()
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Put(u, f, layouts: L(("manual", "list"), ("inline.manual", "grid")));
        Put(u, f, layouts: L(("inline.flat", "carousel")));
        var s = _prefs.Get(u, f)!;
        Assert.Equal("list", s.Layouts!["manual"]);
        Assert.Equal("grid", s.Layouts["inline.manual"]);
        Assert.Equal("carousel", s.Layouts["inline.flat"]);
        Assert.False(s.Layouts.ContainsKey("flat"));
    }

    [Theory]
    [InlineData("inline.table", "grid")]
    [InlineData("inline.", "grid")]
    [InlineData("inline.manual", "tiles")]
    [InlineData("table", "grid")]
    [InlineData("manual", "tiles")]
    [InlineData("manual", "")]
    public void InvalidLayoutsAreRefusedAndNothingIsWritten(string mode, string layout)
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Throws<FranchiseException>(() => Put(u, f, layouts: L((mode, layout))));
        Assert.Null(_prefs.Get(u, f));
        Assert.False(Directory.Exists(Path.Combine(_w.Root, "preferences")) && Directory.EnumerateFiles(Path.Combine(_w.Root, "preferences")).Any());
    }

    [Theory]
    [InlineData("table", "k:1")]
    [InlineData("flat", "")]
    [InlineData("flat", "bad\nkey")]
    public void InvalidEntriesAreRefused(string mode, string key)
    {
        var (u, f) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Throws<FranchiseException>(() => Put(u, f, entries: L((mode, key))));
        Assert.Throws<FranchiseException>(() => Put(u, f, entries: L(("flat", new string('x', 81)))));
    }

    [Fact]
    public void AFileWrittenBy0600LoadsUnchangedAndAFileWithoutLayoutsIsWrittenInTheOldShape()
    {
        var (u, f, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(_w.Root, "preferences"));
        System.IO.File.WriteAllText(Path.Combine(_w.Root, "preferences", u.ToString("N") + ".json"),
            $$"""{ "schemaVersion": 1, "franchises": { "{{f:N}}": { "viewId": "{{v}}", "mode": "chronological", "updated": "2026-12-05T12:00:00Z", "rev": 4 } } }""");
        var s = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance).Get(u, f)!;
        Assert.Equal((v, "chronological", 4L), (s.ViewId, s.Mode, s.Rev));
        Assert.Null(s.Layouts);
        Assert.Null(s.Entries);
        var store = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance);
        store.Set(u, f, null, "flat", 4, DateTime.UtcNow);
        Assert.DoesNotContain("layouts", FileOf(u));          // nothing new is written until a layout or entry is chosen
        Assert.DoesNotContain("entries", FileOf(u));
        var withLayout = store.Set(u, f, null, null, 5, DateTime.UtcNow, L(("manual", "grid")));
        Assert.Equal((v, "flat", 6L), (withLayout.Current.ViewId, withLayout.Current.Mode, withLayout.Current.Rev));   // the older choices are kept
    }

    // The 0.6.0.0 reader (its record had no layout fields) reads a file with them and ignores them; when 0.6.0.0 writes the file back the new fields are gone.
    private sealed record Old(Guid? ViewId, string? Mode, DateTime Updated, long Rev = 0);
    private sealed class OldFile { public int SchemaVersion { get; set; } = 1; public Dictionary<string, Old> Franchises { get; set; } = []; }

    [Fact]
    public void Version0600ReadsAFileWithLayoutsAndDropsTheNewFieldsWhenItWritesAgain()
    {
        var (u, f, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Put(u, f, v, "manual", L(("manual", "grid")), L(("flat", "k:1")));
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var old = JsonSerializer.Deserialize<OldFile>(FileOf(u), json)!;
        Assert.Equal((v, "manual"), (old.Franchises[f.ToString("N")].ViewId, old.Franchises[f.ToString("N")].Mode));
        var rewritten = JsonSerializer.Serialize(old, json);
        Assert.DoesNotContain("layouts", rewritten);
        Assert.DoesNotContain("entries", rewritten);
        Assert.Equal(1, old.SchemaVersion);   // the file format number did not change, so 0.6.0.0 does not refuse the file
    }

    [Fact]
    public void LayoutsOfOtherUsersAreNeverReadOrChanged()
    {
        var (a, b, f) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Put(a, f, layouts: L(("manual", "grid")));
        Put(b, f, layouts: L(("manual", "list")));
        Assert.Equal("grid", _prefs.Get(a, f)!.Layouts!["manual"]);
        Assert.Equal("list", _prefs.Get(b, f)!.Layouts!["manual"]);
        Assert.NotEqual(FileOf(a), FileOf(b));
    }
}
