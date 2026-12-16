using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.5.1: franchise templates (D-053).</summary>
public sealed class TemplateTests : IDisposable
{
    private const string Sample = """
        {
          "format": "franchise-organizer-template",
          "templateVersion": 1,
          "name": "Example Saga",
          "description": "Main series, the film between seasons 1 and 2, and the spin-off.",
          "titles": [
            { "key": "main", "kind": "series", "title": "Example Saga", "year": 2001, "ids": { "Tvdb": "70001", "Tmdb": "10001" } },
            { "key": "film", "kind": "movie", "title": "Example Saga: The Movie", "year": 2003, "ids": { "Tmdb": "20002", "Imdb": "tt0200002" } },
            { "key": "spin", "kind": "series", "title": "Example Saga: Origins", "year": 2010, "ids": { "Tvdb": "70003" } },
            { "key": "making", "kind": "movie", "title": "Making Example Saga", "year": 2004, "ids": { "Tmdb": "30004" } }
          ],
          "orders": [
            {
              "name": "Story order",
              "presentation": "flat",
              "entries": [
                { "season": "main", "number": 1, "first": 1, "last": 12, "name": "Season 1 · Part 1" },
                { "item": "film", "category": "movie", "anchor": { "series": "main", "season": 1, "episode": 12 }, "date": "2003-05-01" },
                { "season": "main", "number": 1, "first": 13 },
                { "series": "spin", "hiddenEpisodes": [ { "season": 0, "episode": 1 } ], "hiddenSeasons": [ 0 ] },
                { "group": "Extras", "kind": "category", "items": [ { "item": "making", "category": "featurette" } ] }
              ]
            },
            {
              "name": "Release order",
              "presentation": "grouped",
              "ordering": "chronological",
              "entries": [ { "series": "main", "seasonNames": { "2": "The Return" }, "dates": [ { "season": 2, "episode": 1, "date": "2004-03-01" } ] }, { "item": "film", "category": "movie" }, { "series": "spin" } ]
            }
          ]
        }
        """;

    private readonly World _w = new();

    public TemplateTests()
    {
        Templates = new TemplateService(_w.Library, _w.Resolver);
    }

    private TemplateService Templates { get; }

    public void Dispose() => _w.Dispose();

    private static FranchiseTemplate Parsed(string? text = null) => TemplateReader.Parse(text ?? Sample);

    private static string Edit(Func<string, string> change) => change(Sample);

    private static FranchiseException Refused(string text) => Assert.Throws<FranchiseException>(() => TemplateReader.Parse(text));

    private (MediaItem Main, MediaItem Film, MediaItem Spin) Library(bool spin = true)
    {
        var main = _w.Library.Add("Example Saga", ids: [("Tvdb", "70001"), ("Tmdb", "10001")]);
        var film = _w.Library.Add("Example Saga: The Movie", MediaKind.Movie, ids: [("Tmdb", "20002")]);
        var origins = spin ? _w.Library.Add("Example Saga: Origins", ids: ("Tvdb", "70003")) : null!;
        _w.Library.Add("Making Example Saga", MediaKind.Movie, ids: ("Tmdb", "30004"));
        return (main, film, origins);
    }

    // ---- the format

    [Fact]
    public void TheSampleOfTheSpecificationIsValid()
    {
        var t = Parsed();
        Assert.Equal("Example Saga", t.Name);
        Assert.Equal(4, t.Titles.Count);
        Assert.Equal(2, t.Orders.Count);
    }

    // The same files are checked by the submission workflow (tests/web/community.test.mjs), so the two
    // validators cannot drift apart: a template the workflow publishes is one the plugin can read.
    public static TheoryData<string> SharedValid() => Shared("valid");

    public static TheoryData<string> SharedInvalid() => Shared("invalid");

    private static TheoryData<string> Shared(string kind)
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "templates", kind), "*.json").Order(StringComparer.Ordinal)) { data.Add(Path.GetFileName(file)); }
        return data;
    }

    private static string SharedText(string kind, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "templates", kind, name));

    [Theory]
    [MemberData(nameof(SharedValid))]
    public void SharedValidTemplatesAreAccepted(string name) => Assert.NotNull(TemplateReader.Parse(SharedText("valid", name)));

    [Theory]
    [MemberData(nameof(SharedInvalid))]
    public void SharedInvalidTemplatesAreRefused(string name) => Assert.Equal(FranchiseError.Invalid, Refused(SharedText("invalid", name)).Error);

    [Fact]
    public void TheSharedSampleIsTheSpecificationSample() => Assert.Equal(Sample.ReplaceLineEndings("\n").Trim(), SharedText("valid", "example-saga.json").ReplaceLineEndings("\n").Trim());

    [Theory]
    [InlineData("\"year\": 2001,", "\"year\": 2001, \"path\": \"/media/x\",", "path")]                       // unknown property (a path!)
    [InlineData("\"name\": \"Example Saga\",", "\"name\": \"Example Saga\", \"name\": \"Other\",", "")]       // duplicate property
    [InlineData("\"templateVersion\": 1,", "\"templateVersion\": 1, // comment\n", "")]                      // comment
    [InlineData("\"Tvdb\": \"70003\" }", "\"Tvdb\": \"70003\", }", "")]                                       // trailing comma
    [InlineData("\"Tvdb\": \"70003\"", "\"Tvdb\": \"<script>\"", "not a valid Tvdb ID")]
    [InlineData("\"Imdb\": \"tt0200002\"", "\"Imdb\": \"200002\"", "not a valid Imdb ID")]
    [InlineData("\"Tvdb\": \"70003\"", "\"Anidb\": \"5\"", "not a supported provider")]
    [InlineData("{ \"series\": \"spin\" }", "{ \"series\": \"nope\" }", "no title has the key")]
    [InlineData("{ \"series\": \"spin\" }", "{ \"series\": \"film\" }", "not a series")]
    [InlineData("{ \"series\": \"spin\" }", "{ \"series\": \"main\" }", "already in this order")]
    [InlineData("{ \"series\": \"spin\" }", "{ \"series\": \"spin\", \"item\": \"film\" }", "exactly one of")]
    [InlineData("\"first\": 13", "\"first\": 13, \"last\": 2", "first cannot come after last")]
    [InlineData("\"date\": \"2004-03-01\"", "\"date\": \"1066-10-14\"", "is not a date")]
    [InlineData("\"name\": \"Story order\",", "\"name\": \"Story order\", \"hidden\": true,", "cannot be hidden")]
    [InlineData("\"key\": \"spin\"", "\"key\": \"main\"", "is used twice")]
    [InlineData("\"key\": \"spin\"", "\"key\": \"sp in\"", "letters, digits")]
    public void AnythingOutsideTheFormatIsRefusedWithAReason(string from, string to, string reason)
    {
        Assert.Contains(from, Sample);
        var refusal = Refused(Edit(s => s.Replace(from, to, StringComparison.Ordinal)));
        Assert.Equal(FranchiseError.Invalid, refusal.Error);
        Assert.Contains(reason, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ANewerVersionIsRefusedAsNewerNotAsBroken()
    {
        var refusal = Refused(Edit(s => s.Replace("\"templateVersion\": 1", "\"templateVersion\": 2, \"somethingNew\": true", StringComparison.Ordinal)));
        Assert.Contains("newer version of the plugin", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OtherFilesAndOversizedFilesAreRefused()
    {
        Assert.Contains("not a franchise template", Refused("{\"exportVersion\":1,\"franchises\":[]}").Message, StringComparison.Ordinal);
        Assert.Contains("not valid JSON", Refused("{ nope").Message, StringComparison.Ordinal);
        var huge = Edit(s => s.Replace("\"description\": \"", "\"description\": \"" + new string('x', TemplateReader.MaxBytes), StringComparison.Ordinal));
        Assert.Contains("larger than 1 MB", Refused(huge).Message, StringComparison.Ordinal);
        var padding = TemplateReader.MaxBytes - Encoding.UTF8.GetByteCount(Sample);
        Assert.Equal("Example Saga", TemplateReader.Parse(Sample + new string(' ', padding)).Name); // exactly 1 MB is accepted
        Assert.Contains("larger than 1 MB", Refused(Sample + new string(' ', padding + 1)).Message, StringComparison.Ordinal);
        Assert.Contains("description", Refused(Edit(s => s.Replace("\"description\": \"", "\"description\": \"" + new string('x', 2001), StringComparison.Ordinal))).Message, StringComparison.Ordinal);
        Assert.Contains("control characters", Refused(Edit(s => s.Replace("\"Example Saga\",\n  \"description", "\"Example\\u0007Saga\",\n  \"description", StringComparison.Ordinal))).Message, StringComparison.Ordinal);
    }

    // ---- matching in this library

    [Fact]
    public void PreviewSaysFoundAmbiguousOrMissingAndWhatDependsOnEachTitle()
    {
        var main = _w.Library.Add("Example Saga", ids: ("Tvdb", "70001"));
        var film1080 = _w.Library.Add("Example Saga: The Movie", MediaKind.Movie, "/movies/1080/film.mkv", ("Tmdb", "20002"));
        var film4k = _w.Library.Add("Example Saga: The Movie", MediaKind.Movie, "/movies/4k/film.mkv", ("Tmdb", "20002"));

        var preview = Templates.Preview(Parsed(), _ => true);

        var byKey = preview.Titles.ToDictionary(t => t.Key);
        Assert.Equal(TitleStatus.Found, byKey["main"].Status);
        Assert.Equal(main.Id, Assert.Single(byKey["main"].Candidates).ItemId);
        Assert.Equal(TitleStatus.Ambiguous, byKey["film"].Status);
        Assert.Equal(new[] { film1080.Id, film4k.Id }.Order(), byKey["film"].Candidates.Select(c => c.ItemId).Order());
        Assert.Equal(TitleStatus.Missing, byKey["spin"].Status);
        Assert.Equal(new TitleDependents(2, 0, 0, 1), byKey["spin"].Dependents);
        Assert.Equal(new TitleDependents(3, 1, 1, 0), byKey["main"].Dependents);
        Assert.Equal(new TitleDependents(2, 0, 1, 0), byKey["film"].Dependents);
        Assert.Equal(new TemplateOrderSummary("Story order", false, false, 5, 2, 1, 1, 1, 1), preview.Orders[0]);
        Assert.True(preview.Orders[1].Chronological);
    }

    [Fact]
    public void ItemsTheAdministratorCannotSeeAreNeverOffered()
    {
        var (main, film, _) = Library(spin: false);
        var preview = Templates.Preview(Parsed(), id => id != film.Id);

        Assert.Equal(TitleStatus.Missing, preview.Titles.Single(t => t.Key == "film").Status);
        Assert.Empty(preview.Titles.Single(t => t.Key == "film").Candidates);
        var refusal = Assert.Throws<FranchiseException>(() => Templates.Build(Parsed(), [new TemplateChoice("film", TitleUse.Item, film.Id)], id => id != film.Id, TemplateTarget.New));
        Assert.Contains("not an accessible movie", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAmbiguousTitleMustBeChosen()
    {
        Library();
        var copy = _w.Library.Add("Example Saga: The Movie", MediaKind.Movie, "/movies/4k/film.mkv", ("Tmdb", "20002"));

        var refusal = Assert.Throws<FranchiseException>(() => Templates.Build(Parsed(), [], _ => true, TemplateTarget.New));
        Assert.Contains("choose which one", refusal.Message, StringComparison.Ordinal);

        var doc = Templates.Build(Parsed(), [new TemplateChoice("film", TitleUse.Item, copy.Id)], _ => true, TemplateTarget.New);
        Assert.Contains(doc.Sources, s => s.Ref.LastItemId == copy.Id);
    }

    [Fact]
    public void ASuggestionOrAnyItemCanBeChosenButNotTheWrongKindOrTheSameItemTwice()
    {
        var (main, film, _) = Library(spin: false);
        var lookalike = _w.Library.Add("Example Saga Origins", ids: ("Tvdb", "81234"));

        var doc = Templates.Build(Parsed(), [new TemplateChoice("spin", TitleUse.Item, lookalike.Id)], _ => true, TemplateTarget.New);
        Assert.Contains(doc.Sources, s => s.Ref.LastItemId == lookalike.Id);

        Assert.Contains("not an accessible series", Assert.Throws<FranchiseException>(() => Templates.Build(Parsed(), [new TemplateChoice("spin", TitleUse.Item, film.Id)], _ => true, TemplateTarget.New)).Message, StringComparison.Ordinal);
        Assert.Contains("would use the same item", Assert.Throws<FranchiseException>(() => Templates.Build(Parsed(), [new TemplateChoice("spin", TitleUse.Item, main.Id)], _ => true, TemplateTarget.New)).Message, StringComparison.Ordinal);
    }

    // ---- building

    [Fact]
    public async Task ANewFranchiseHasEveryOrderSplitAnchorGroupAndCorrection()
    {
        var (main, film, spin) = Library();
        var doc = Templates.Build(Parsed(), null, _ => true, TemplateTarget.New);
        var stored = await _w.Store.CreateAsync(doc);

        var story = stored.Document.Views[0];
        Assert.Equal("Story order", story.Name);
        Assert.Equal(Presentation.Flat, story.Presentation);
        var parts = story.Nodes.OfType<SeasonNode>().ToList();
        Assert.Equal([(1, (int?)1, (int?)12), (1, 13, null)], parts.Select(p => (p.SeasonNumber, p.FirstEpisode, p.LastEpisode)));
        var placed = story.Nodes.OfType<ItemNode>().Single();
        Assert.Equal(new EpisodeAnchor(parts[0].SourceId, 1, 12, AnchorPlacement.After), placed.Anchor);
        Assert.Equal(EntryCategory.Movie, placed.Category);
        Assert.Contains(story.EntryOverrides, o => o.Key == new EntryKey(placed.Id, null, null) && o.Date == new DateTime(2003, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Contains(story.SectionOverrides, o => o.Key == new SectionKey(parts[0].Id, null) && o.DisplayName == "Season 1 · Part 1");
        var spinNode = story.Nodes.OfType<SeriesNode>().Single();
        Assert.Contains(story.SectionOverrides, o => o.Key == new SectionKey(spinNode.Id, 0) && o.Hidden);
        Assert.Contains(story.EntryOverrides, o => o.Key == new EntryKey(spinNode.Id, 0, 1) && o.Hidden && o.Date is null);
        Assert.Equal(EntryCategory.Featurette, story.Nodes.OfType<GroupNode>().Single().Children.Single().Category);

        var release = stored.Document.Views[1];
        Assert.Equal(ViewOrdering.Chronological, release.Ordering);
        var mainNode = release.Nodes.OfType<SeriesNode>().First();
        Assert.Contains(release.SectionOverrides, o => o.Key == new SectionKey(mainNode.Id, 2) && o.DisplayName == "The Return");
        Assert.Contains(release.EntryOverrides, o => o.Key == new EntryKey(mainNode.Id, 2, 1) && o.Date == new DateTime(2004, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new[] { main.Id, film.Id, spin.Id }, stored.Document.Sources.Take(3).Select(s => s.Ref.LastItemId));
        Assert.Equal(4, stored.Document.SchemaVersion); // ranges
    }

    [Fact]
    public async Task AMissingTitleIsKeptAndAppearsOnItsOwnWhenTheMediaIsAdded()
    {
        Library(spin: false);
        var doc = Templates.Build(Parsed(), null, _ => true, TemplateTarget.New);
        var stored = await _w.Store.CreateAsync(doc);

        var kept = stored.Document.Sources.Single(s => s.Ref.Title == "Example Saga: Origins");
        Assert.Equal(Guid.Empty, kept.Ref.LastItemId);
        Assert.Null(kept.Ref.Path);
        Assert.Equal("70003", kept.Ref.ProviderIds["Tvdb"]);
        Assert.Equal(ResolutionStatus.Missing, _w.Resolver.Resolve(kept.Ref).Status);
        Assert.Contains(stored.Document.Views[0].Nodes, n => ViewNodes.SourceOf(n) == kept.Id); // its entries stay

        var added = _w.Library.Add("Example Saga: Origins", ids: ("Tvdb", "70003"));
        var now = _w.Resolver.Resolve(kept.Ref);
        Assert.Equal(ResolutionStatus.Resolved, now.Status);
        Assert.Equal(added.Id, now.Item!.Id);
    }

    /// <summary>Final review: a version that is not a number is a readable refusal, not a server error.</summary>
    [Fact]
    public void AVersionThatIsNotANumberIsRefused()
        => Assert.Equal(FranchiseError.Invalid, Refused(Edit(s => s.Replace("\"templateVersion\": 1", "\"templateVersion\": \"2\"", StringComparison.Ordinal))).Error);

    /// <summary>Final review: a kept-as-missing title is pinned to the item it first matches, so a second copy does not make it ambiguous.</summary>
    [Fact]
    public async Task AMissingTitleIsPinnedOnceFoundAndStaysFoundWhenACopyIsAdded()
    {
        Library(spin: false);
        var stored = await _w.Store.CreateAsync(Templates.Build(Parsed(), null, _ => true, TemplateTarget.New));
        var keptId = stored.Document.Sources.Single(s => s.Ref.Title == "Example Saga: Origins").Id;

        var added = _w.Library.Add("Example Saga: Origins", ids: ("Tvdb", "70003"));
        await _w.Projector.SyncAsync(stored.Document.Id);
        var kept = (await _w.Store.GetAsync(stored.Document.Id))!.Document.Sources.Single(s => s.Id == keptId);
        Assert.Equal(added.Id, kept.Ref.LastItemId);
        Assert.False(ReferenceResolver.IsNeverMatched(kept.Ref));

        _w.Library.Add("Example Saga: Origins (4K)", ids: ("Tvdb", "70003"));
        var now = _w.Resolver.Resolve(kept.Ref);
        Assert.Equal(ResolutionStatus.Resolved, now.Status);
        Assert.Equal(added.Id, now.Item!.Id);
    }

    private static string Bonus(params string[] names) => $$"""
        {
          "format": "franchise-organizer-template", "templateVersion": 1, "name": "Bonus",
          "titles": [ {{string.Join(", ", names.Select((n, i) => $$"""{ "key": "b{{i}}", "kind": "movie", "title": "{{n}}", "ids": {} }"""))}} ],
          "orders": [ { "name": "Bonus order", "presentation": "flat", "entries": [ {{string.Join(", ", names.Select((_, i) => $$"""{ "item": "b{{i}}" }"""))}} ] } ]
        }
        """;

    /// <summary>Final review: titles without provider IDs are only the same source when they have the same title.</summary>
    [Fact]
    public async Task TitlesWithoutIdsAreNotMergedIntoOneSource()
    {
        var first = await _w.Store.CreateAsync(Templates.Build(TemplateReader.Parse(Bonus("Bonus A")), null, _ => true, TemplateTarget.New));

        var doc = Templates.Build(TemplateReader.Parse(Bonus("Bonus B", "Bonus C", "Bonus A")), null, _ => true, TemplateTarget.Add, first.Document);

        Assert.Equal(3, doc.Sources.Count);
        Assert.Equal(["Bonus A", "Bonus B", "Bonus C"], doc.Sources.Select(s => s.Ref.Title).Order());
        Assert.Equal(first.Document.Sources[0].Id, doc.Sources.Single(s => s.Ref.Title == "Bonus A").Id); // the same title is reused
    }

    /// <summary>Final review: a title no viewing order uses is not added to the franchise.</summary>
    [Fact]
    public void ATitleNoOrderUsesIsNotAdded()
    {
        Library();
        var text = Edit(s => s.Replace("""{ "key": "making", "kind": "movie", "title": "Making Example Saga", "year": 2004, "ids": { "Tmdb": "30004" } }""",
            """{ "key": "making", "kind": "movie", "title": "Making Example Saga", "year": 2004, "ids": { "Tmdb": "30004" } }, { "key": "unused", "kind": "movie", "title": "Unused", "ids": { "Tmdb": "40005" } }""", StringComparison.Ordinal));
        var doc = Templates.Build(Parsed(text), null, _ => true, TemplateTarget.New);
        Assert.DoesNotContain(doc.Sources, s => s.Ref.Title == "Unused");
        Assert.Equal(4, doc.Sources.Count);
    }

    // A template of movies without IDs: the first "used" are in its one order, the rest are listed but in no order.
    private static string Movies(string prefix, int used, int unused = 0)
    {
        var names = Enumerable.Range(0, used + unused).Select(i => $"{prefix} {i}").ToList();
        var titles = string.Join(", ", names.Select((n, i) => $$"""{ "key": "m{{i}}", "kind": "movie", "title": "{{n}}", "ids": {} }"""));
        var entries = string.Join(", ", Enumerable.Range(0, used).Select(i => $$"""{ "item": "m{{i}}" }"""));
        return $$"""{ "format": "franchise-organizer-template", "templateVersion": 1, "name": "{{prefix}}", "titles": [ {{titles}} ], "orders": [ { "name": "{{prefix}} order", "presentation": "flat", "entries": [ {{entries}} ] } ] }""";
    }

    private async Task<FranchiseDocument> FranchiseWith(int titles)
        => (await _w.Store.CreateAsync(Templates.Build(TemplateReader.Parse(Movies("Old", titles)), null, _ => true, TemplateTarget.New))).Document;

    /// <summary>1.0.0.1: titles no order uses do not count towards the limit when a template is added.</summary>
    [Fact]
    public async Task UnusedTemplateTitlesDoNotCountTowardsTheLimit()
    {
        var into = await FranchiseWith(90);
        var doc = Templates.Build(TemplateReader.Parse(Movies("New", used: 5, unused: 15)), null, _ => true, TemplateTarget.Add, into);
        Assert.Equal(95, doc.Sources.Count);
        Assert.All(into.Sources, s => Assert.Contains(doc.Sources, k => k.Id == s.Id)); // every existing source is kept
    }

    /// <summary>1.0.0.1: exactly the limit is allowed; one more is refused with the final count.</summary>
    [Fact]
    public async Task TheLimitIsCheckedOnTheTitlesKept()
    {
        var into = await FranchiseWith(90);
        Assert.Equal(FranchiseEditor.MaxSources, Templates.Build(TemplateReader.Parse(Movies("New", used: 10, unused: 5)), null, _ => true, TemplateTarget.Add, into).Sources.Count);

        var refusal = Assert.Throws<FranchiseException>(() => Templates.Build(TemplateReader.Parse(Movies("New", used: 11, unused: 5)), null, _ => true, TemplateTarget.Add, into));
        Assert.Equal(FranchiseError.Invalid, refusal.Error);
        Assert.Contains("at most 100 titles; this would make 101", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>1.0.0.1: replacing drops the franchise's old titles first, so a full template still fits.</summary>
    [Fact]
    public async Task ReplacingWithAFullTemplateFits()
    {
        var into = await FranchiseWith(90);
        Assert.Equal(100, Templates.Build(TemplateReader.Parse(Movies("New", used: 100)), null, _ => true, TemplateTarget.Replace, into).Sources.Count);
    }

    [Fact]
    public void ANeverMatchedTitleIsNotMatchedWhenItsIdsDisagree()
    {
        var reference = new MediaRef { Kind = MediaKind.Series, LastItemId = Guid.Empty, ProviderIds = new Dictionary<string, string> { ["Tvdb"] = "1", ["Tmdb"] = "2" } };
        _w.Library.Add("Other", ids: [("Tvdb", "1"), ("Tmdb", "99")]);
        Assert.Equal(ResolutionStatus.Ambiguous, _w.Resolver.Resolve(reference).Status);
    }

    [Fact]
    public void LeavingATitleOutRemovesWhatDependsOnItAndUnanchorsFilms()
    {
        Library();
        var doc = Templates.Build(Parsed(), [new TemplateChoice("main", TitleUse.Omit)], _ => true, TemplateTarget.New);

        Assert.Equal(3, doc.Sources.Count);
        var story = doc.Views[0];
        Assert.Empty(story.Nodes.OfType<SeasonNode>());
        Assert.Null(story.Nodes.OfType<ItemNode>().Single().Anchor); // the film stays, unanchored
        Assert.DoesNotContain(story.SectionOverrides, o => o.DisplayName == "Season 1 · Part 1");
        Assert.Empty(doc.Views[1].EntryOverrides);

        var nothing = Assert.Throws<FranchiseException>(() => Templates.Build(Parsed(), [new("main", TitleUse.Omit), new("film", TitleUse.Omit), new("spin", TitleUse.Omit), new("making", TitleUse.Omit)], _ => true, TemplateTarget.New));
        Assert.Contains("nothing to show", nothing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ChoicesMustNameTitlesOfTheTemplate()
    {
        Library();
        Assert.Throws<FranchiseException>(() => Templates.Build(Parsed(), [new TemplateChoice("ghost", TitleUse.Omit)], _ => true, TemplateTarget.New));
        Assert.Throws<FranchiseException>(() => Templates.Build(Parsed(), [new("main", TitleUse.Omit), new("main", TitleUse.Missing)], _ => true, TemplateTarget.New));
    }

    // ---- saving a franchise as a template

    [Fact]
    public async Task SavingAsATemplateCarriesNoServerDetailsAndRoundTrips()
    {
        var (main, film, spin) = Library();
        var original = await _w.Store.CreateAsync(Templates.Build(Parsed(), null, _ => true, TemplateTarget.New));

        var export = TemplateService.Export(original.Document);
        var json = TemplateReader.Write(export.Template);

        foreach (var secret in new[] { main.Id.ToString(), main.Id.ToString("N"), film.Id.ToString("N"), "/media/", original.Document.Id.ToString("N"), "lastItemId", "path" })
        {
            Assert.DoesNotContain(secret, json, StringComparison.OrdinalIgnoreCase);
        }

        var again = Templates.Build(TemplateReader.Parse(json), null, _ => true, TemplateTarget.New);
        string Shape(FranchiseDocument d) => JsonSerializer.Serialize(d.Views.Select(v => new
        {
            v.Name, v.Presentation, v.Ordering, v.Hidden,
            Nodes = v.All().Select(n => n.GetType().Name + (n is SeasonNode s ? $"{s.SeasonNumber}:{s.FirstEpisode}-{s.LastEpisode}" : n is ItemNode i ? $"{i.Category}:{i.Anchor?.Season}/{i.Anchor?.Episode}" : string.Empty)),
            Sections = v.SectionOverrides.Select(o => $"{o.Key.SeasonNumber}:{o.DisplayName}:{o.Hidden}"),
            Entries = v.EntryOverrides.Select(o => $"{o.Key.Season}/{o.Key.Episode}:{o.Date:yyyy-MM-dd}:{o.Hidden}")
        }));
        Assert.Equal(Shape(original.Document), Shape(again));
        Assert.Empty(export.Warnings);
    }

    [Fact]
    public async Task ATitleWithoutProviderIdsIsSavedWithAWarning()
    {
        var bare = _w.Library.Add("Home Videos", MediaKind.Movie);
        var stored = await _w.Create("Family", bare);

        var export = TemplateService.Export(stored.Document);

        Assert.Empty(export.Template.Titles.Single().Ids);
        Assert.Contains(export.Warnings, w => w.Contains("Home Videos", StringComparison.Ordinal) && w.Contains("by hand", StringComparison.Ordinal));
        Assert.Equal(TitleStatus.Missing, Templates.Preview(TemplateReader.Parse(TemplateReader.Write(export.Template)), _ => true).Titles.Single().Status);
    }

    [Fact]
    public async Task AFranchiseTooLargeForATemplateIsRefusedWithTheReason()
    {
        // Every order at the franchise limits (20 orders of 500 ranged seasons) is valid as a franchise, but its template would be over 1 MB.
        var stored = await Existing();
        var source = stored.Document.Sources[0].Id;
        var huge = stored.Document with
        {
            Views = Enumerable.Range(1, DocumentValidator.MaxViews).Select(v => stored.Document.Views[0] with
            {
                Id = Guid.NewGuid(),
                Name = $"Order {v}",
                Hidden = false,
                Nodes = Enumerable.Range(1, DocumentValidator.MaxNodes).Select(n => (ViewNode)new SeasonNode { Id = Guid.NewGuid(), SourceId = source, SeasonNumber = n, FirstEpisode = 10000 + n, LastEpisode = 20000 + n }).ToList()
            }).ToList()
        };

        var refusal = Assert.Throws<FranchiseException>(() => TemplateService.Export(huge));
        Assert.Equal(FranchiseError.Invalid, refusal.Error);
        Assert.Matches(@"too large to save as a template: the file would be \d+ KB, and a template can be at most 1 MB", refusal.Message);

        // One order of the same size fits easily.
        Assert.Single(TemplateService.Export(huge with { Views = [huge.Views[0]] }).Template.Orders);
    }

    // ---- replacing, adding and undoing

    private async Task<StoredFranchise> Existing()
    {
        var old = _w.Library.Add("Old Show", ids: ("Tvdb", "555"));
        var stored = await _w.Create("My Saga", old);
        await _w.Projector.SyncAsync(stored.Document.Id);
        stored = (await _w.Store.GetAsync(stored.Document.Id))!;
        Assert.NotNull(stored.Document.CollectionId);
        return await _w.Store.UpdateAsync(stored.Document.Id, stored.ETag, d => d with
        {
            Views = [d.Views[0] with { Name = "Release order" }, d.Views[0] with { Id = Guid.NewGuid(), Name = "Watch guide", Hidden = true }]
        });
    }

    private AdminTemplatesController Controller() => new(_w.Store, Templates, new CommunityTemplates(new Http(_ => new HttpResponseMessage(HttpStatusCode.NotFound))), _w.Projector, _w.Users, _w.Settings)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([], "test")) } }
    };

    private static JsonElement Element(string text = Sample) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public async Task ReplaceNeedsTheTypedNameAndTheCurrentVersion()
    {
        Library();
        var existing = await Existing();
        var controller = Controller();
        var request = new TemplateApplyRequest(Element(), TemplateTarget.Replace, existing.Document.Id, null, null, "my saga");

        Assert.Contains("to confirm", (await Assert.ThrowsAsync<FranchiseException>(() => controller.Apply(request, existing.ETag))).Message, StringComparison.Ordinal);
        Assert.Equal(FranchiseError.PreconditionRequired, (await Assert.ThrowsAsync<FranchiseException>(() => controller.Apply(request with { Confirm = "My Saga" }))).Error);
        Assert.Equal(FranchiseError.PreconditionFailed, (await Assert.ThrowsAsync<FranchiseException>(() => controller.Apply(request with { Confirm = "My Saga" }, "\"r1-0000\""))).Error);
        Assert.Equal(existing.Document.Revision, (await _w.Store.GetAsync(existing.Document.Id))!.Document.Revision);
    }

    [Fact]
    public async Task ReplaceKeepsTheFranchiseAndTheOrdersUsersChoseByNameAndCanBeUndone()
    {
        Library();
        var existing = await Existing();
        var controller = Controller();

        var preview = (await controller.Preview(new TemplatePreviewRequest(Element(), TemplateTarget.Replace, existing.Document.Id))).Value!;
        Assert.Equal(["Watch guide"], preview.Target!.OrdersLost);
        Assert.Equal(existing.ETag, preview.Target.ETag);

        var result = (await controller.Apply(new TemplateApplyRequest(Element(), TemplateTarget.Replace, existing.Document.Id, null, null, "My Saga"), existing.ETag)).Value!;

        var after = (await _w.Store.GetAsync(existing.Document.Id))!.Document;
        Assert.Equal("My Saga", after.Name);
        Assert.Equal(existing.Document.CollectionId, after.CollectionId);
        Assert.Equal(["Story order", "Release order"], after.Views.Select(v => v.Name));
        Assert.Equal(existing.Document.Views[0].Id, after.Views[1].Id); // "Release order" kept its ID
        Assert.DoesNotContain(after.Sources, s => s.Ref.Title == "Old Show");
        Assert.Equal(existing.Document.Revision, result.Before);

        await controller.Undo(new TemplateUndoRequest(existing.Document.Id, result.Before!.Value, result.Applied));
        var undone = (await _w.Store.GetAsync(existing.Document.Id))!.Document;
        Assert.Equal(JsonSerializer.Serialize(existing.Document.Views), JsonSerializer.Serialize(undone.Views));
        Assert.Equal(JsonSerializer.Serialize(existing.Document.Sources), JsonSerializer.Serialize(undone.Sources));
    }

    [Fact]
    public async Task UndoIsRefusedOnceTheFranchiseWasChangedAgain()
    {
        Library();
        var existing = await Existing();
        var controller = Controller();
        var result = (await controller.Apply(new TemplateApplyRequest(Element(), TemplateTarget.Replace, existing.Document.Id, "Renamed", null, "My Saga"), existing.ETag)).Value!;
        var now = (await _w.Store.GetAsync(existing.Document.Id))!;
        await _w.Store.UpdateAsync(now.Document.Id, now.ETag, d => d with { Name = "Edited by hand" });

        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => controller.Undo(new TemplateUndoRequest(existing.Document.Id, result.Before!.Value, result.Applied)));
        Assert.Equal(FranchiseError.PreconditionFailed, refusal.Error);
        Assert.Equal("Edited by hand", (await _w.Store.GetAsync(existing.Document.Id))!.Document.Name);
    }

    [Fact]
    public async Task AddKeepsTheExistingOrdersAndSourcesAndRenamesAClash()
    {
        var (main, _, _) = Library();
        var existing = await _w.Create("My Saga", main);
        existing = await _w.Store.UpdateAsync(existing.Document.Id, existing.ETag, d => d with { Views = [d.Views[0] with { Name = "Release order" }] });

        var result = (await Controller().Apply(new TemplateApplyRequest(Element(), TemplateTarget.Add, existing.Document.Id, null, null, null), existing.ETag)).Value!;

        var after = (await _w.Store.GetAsync(existing.Document.Id))!.Document;
        Assert.Equal(["Release order", "Story order", "Release order (template)"], after.Views.Select(v => v.Name));
        Assert.Equal(JsonSerializer.Serialize(existing.Document.Views[0]), JsonSerializer.Serialize(after.Views[0]));
        Assert.Equal(4, after.Sources.Count);
        Assert.Equal(existing.Document.Sources[0].Id, after.Sources[0].Id); // the series already in it stays the same source
        Assert.All(after.Views.Skip(1).SelectMany(v => v.All()).Select(ViewNodes.SourceOf).OfType<Guid>(), id => Assert.Contains(after.Sources, s => s.Id == id));
        Assert.NotNull(result.Before);
    }

    [Fact]
    public async Task ANewFranchiseFromAControllerRequestIsCreatedAndProjected()
    {
        Library();
        var result = (await Controller().Apply(new TemplateApplyRequest(Element(), TemplateTarget.New, null, "  Custom Name ", null, null))).Value!;

        var stored = (await _w.Store.GetAsync(result.FranchiseId))!.Document;
        Assert.Equal("Custom Name", stored.Name);
        Assert.Null(result.Before);
        Assert.Single(_w.Collections.Sets);
    }

    [Fact]
    public void TheTemplateEndpointsAreForAdministratorsOnly()
    {
        var authorize = Assert.Single(typeof(AdminTemplatesController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>());
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, authorize.Policy);
    }

    // ---- the community collection

    private sealed class Http(Func<HttpRequestMessage, HttpResponseMessage> answer) : IHttpClientFactory
    {
        public List<Uri> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(new Handler(this, answer));

        private sealed class Handler(Http owner, Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                owner.Requests.Add(request.RequestUri!);
                return Task.FromResult(answer(request));
            }
        }
    }

    private static string IndexFor(string sha, string slug = "example-saga-12", int up = 3, int down = 0, string? extra = null) => $$"""
        { "format": "franchise-organizer-template-index", "indexVersion": 1, "generatedAt": "2026-12-16T12:00:00Z", "templates": [
          { "slug": "{{slug}}", "name": "Example Saga", "description": "Story order.", "titles": 3, "orders": 2, "sha256": "{{sha}}", "issue": 12,
            "votesUp": {{up}}, "votesDown": {{down}}, "rating": 4.5, "ratings": 2, "reviews": 1,
            "latestReviews": [ { "author": "someone", "rating": 5, "text": "Worked with my library.", "date": "2026-12-15T10:00:00Z" } ],
            "submitter": "fan-1", "approvedAt": "2026-12-14T10:00:00Z" }{{extra}}
        ] }
        """;

    private static HttpResponseMessage Ok(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task CommunityTemplatesAreListedAndDownloadedOnlyWhenTheyMatchTheIndex()
    {
        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sample)));
        var http = new Http(r => r.RequestUri!.AbsolutePath.EndsWith("/index.json", StringComparison.Ordinal) ? Ok(IndexFor(sha)) : Ok(Sample));
        var community = new CommunityTemplates(http);

        var listing = await community.ListAsync(false, CancellationToken.None);
        var entry = Assert.Single(listing.Templates);
        Assert.Equal("https://github.com/robzombie91/jellyfin-franchise-organizer/issues/12", entry.ReviewUrl);
        Assert.Equal(4.5, entry.Template.Rating);
        Assert.Equal(Sample, await community.GetAsync("example-saga-12", CancellationToken.None));
        Assert.All(http.Requests, u => Assert.Equal("raw.githubusercontent.com", u.Host));
        Assert.All(http.Requests, u => Assert.Empty(u.Query)); // nothing is sent
        Assert.Equal(2, http.Requests.Count); // the index is cached

        await Assert.ThrowsAsync<FranchiseException>(() => community.GetAsync("../secrets", CancellationToken.None));
        await Assert.ThrowsAsync<FranchiseException>(() => community.GetAsync("not-listed", CancellationToken.None));
    }

    [Fact]
    public async Task TheCatalogTheSubmissionWorkflowWritesIsReadByThePlugin()
    {
        // tests/templates/catalog is the output of tools/templates/workflow.mjs (check, approve, then the nightly index)
        // for tests/templates/valid/example-saga.json, with two votes for, one against and two ratings.
        var root = Path.Combine(AppContext.BaseDirectory, "templates", "catalog");
        var http = new Http(r =>
        {
            var path = r.RequestUri!.AbsolutePath;
            var file = path.EndsWith("/index.json", StringComparison.Ordinal) ? "index.json" : Path.Combine("templates", Path.GetFileName(path));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(root, file))) };
        });
        var community = new CommunityTemplates(http);

        var entry = Assert.Single((await community.ListAsync(false, CancellationToken.None)).Templates);
        Assert.Equal("example-saga-42", entry.Template.Slug);
        Assert.Equal((2, 1, 4.5, 2), (entry.Template.VotesUp, entry.Template.VotesDown, entry.Template.Rating, entry.Template.Ratings));
        Assert.Equal("https://github.com/robzombie91/jellyfin-franchise-organizer/issues/42", entry.ReviewUrl);

        var template = TemplateReader.Parse(await community.GetAsync("example-saga-42", CancellationToken.None));
        Assert.Equal(TemplateReader.Write(TemplateReader.Parse(SharedText("valid", "example-saga.json"))), TemplateReader.Write(template));
    }

    [Fact]
    public async Task ATemplateThatDoesNotMatchItsIndexEntryIsRefused()
    {
        var http = new Http(r => r.RequestUri!.AbsolutePath.EndsWith("/index.json", StringComparison.Ordinal) ? Ok(IndexFor(new string('a', 64))) : Ok(Sample));
        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => new CommunityTemplates(http).GetAsync("example-saga-12", CancellationToken.None));
        Assert.Contains("does not match", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{ \"format\": \"other\", \"indexVersion\": 1, \"generatedAt\": \"2026-12-16T12:00:00Z\", \"templates\": [] }")]
    [InlineData("not json")]
    public async Task ABadIndexIsReportedNotUsed(string index)
    {
        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => new CommunityTemplates(new Http(_ => Ok(index))).ListAsync(false, CancellationToken.None));
        Assert.Equal(FranchiseError.Unavailable, refusal.Error);
        Assert.Equal(502, FranchiseExceptionFilterAttribute.StatusFor(refusal.Error));
    }

    [Fact]
    public void IndexEntriesAreChecked()
    {
        CommunityIndex Index(string sha = "", string slug = "ok", int up = 0, string author = "someone") => JsonSerializer.Deserialize<CommunityIndex>(IndexFor(sha.Length == 0 ? new string('b', 64) : sha, slug, up).Replace("\"someone\"", $"\"{author}\"", StringComparison.Ordinal), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;
        Assert.Null(CommunityTemplates.Validate(Index()));
        Assert.NotNull(CommunityTemplates.Validate(Index(slug: "../x")));
        Assert.NotNull(CommunityTemplates.Validate(Index(sha: "nothex")));
        Assert.NotNull(CommunityTemplates.Validate(Index(up: -1)));
        Assert.NotNull(CommunityTemplates.Validate(Index(author: "<img src=x>")));
    }

    [Fact]
    public async Task AnUnpublishedCollectionOrAnOversizedFileSaysSo()
    {
        var missing = await Assert.ThrowsAsync<FranchiseException>(() => new CommunityTemplates(new Http(_ => new HttpResponseMessage(HttpStatusCode.NotFound))).ListAsync(false, CancellationToken.None));
        Assert.Contains("not published yet", missing.Message, StringComparison.Ordinal);
        var huge = await Assert.ThrowsAsync<FranchiseException>(() => new CommunityTemplates(new Http(_ => Ok(new string(' ', CommunityTemplates.MaxIndexBytes + 1)))).ListAsync(false, CancellationToken.None));
        Assert.Contains("too large", huge.Message, StringComparison.Ordinal);
    }
}
