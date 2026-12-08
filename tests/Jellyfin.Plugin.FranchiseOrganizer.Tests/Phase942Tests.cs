using System.Diagnostics;
using System.Globalization;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using MediaBrowser.Model.Dto;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>
/// Phase 9.4.2: date diagnostics and corrections. The fixture is shaped like BUG-009 (two weekly programmes; five episodes of the second carry the first's old dates),
/// but nothing in the code knows any programme: the checks are generic.
/// </summary>
public sealed class Phase942Tests : IDisposable
{
    private static readonly Guid Admin = Guid.NewGuid();
    private readonly World _w = new();
    private readonly DraftService _drafts;
    private readonly DateDiagnostics _dates;

    public Phase942Tests()
    {
        _drafts = new DraftService(_w.Views);
        _dates = new DateDiagnostics(_w.Browser, _w.Users);
    }

    public void Dispose() => _w.Dispose();

    private static DateTime D(int y, int m, int d) => new(y, m, d, 0, 0, 0, DateTimeKind.Utc);

    private static DateOnly O(int y, int m, int d) => new(y, m, d);

    private static string Month(DateTime d) => d.ToString("MMM", CultureInfo.InvariantCulture) + ". " + d.Day.ToString(CultureInfo.InvariantCulture) + ", " + d.Year.ToString(CultureInfo.InvariantCulture);

    // A weekly programme: episode e airs start + 7(e-1) days. jellyfin(e) is the date Jellyfin holds (null for none); files are named "Name - SxEE - Mon. D, YYYY.mkv".
    private (MediaItem Series, List<Guid> Episodes) Weekly(string name, string tvdb, int season, DateTime start, int count, DateTime premiere, Func<int, DateTime, DateTime?>? jellyfin = null, Func<int, DateTime, string?>? file = null)
    {
        var series = _w.Series(name, tvdb);
        _w.Users.Visible.Add(series.Id);
        _w.Users.Dates[series.Id] = premiere;
        var seasonId = Guid.NewGuid();
        _w.Users.SeasonsOf[series.Id] = [new BaseItemDto { Id = seasonId, Name = $"Season {season}", IndexNumber = season }];
        var keys = new List<EpisodeKey>();
        for (var e = 1; e <= count; e++)
        {
            var id = Guid.NewGuid();
            var aired = start.AddDays(7 * (e - 1));
            var date = jellyfin is null ? aired : jellyfin(e, aired);
            keys.Add(new EpisodeKey(id, seasonId, season, e, date));
            _w.Users.Names[id] = $"{name} {season}x{e:00}";
            _w.Users.SeriesOfEpisode[id] = (series.Id, name);
            if (date is { } dd) { _w.Users.Dates[id] = dd; }
            var f = file is null ? $"{name} - {season}x{e:00} - {Month(aired)}.mkv" : file(e, aired);
            if (f is not null) { _w.Users.Files[id] = "/media/tv/" + name + "/" + f; }
        }

        _w.Users.Indexes[series.Id] = keys;
        _w.Users.Visible.UnionWith(keys.Select(k => k.Id));
        return (series, keys.Select(k => k.Id).ToList());
    }

    // Raw-like: Mondays from 1999-08-23. SmackDown-like: Thursdays from 1999-08-26; episodes 4 to 8 carry dates of the other programme from 1994 (BUG-009's shape).
    private async Task<(StoredFranchise F, List<Guid> Raw, List<Guid> Smack)> Wrestling()
    {
        var raw = Weekly("Monday Show", "71", 7, D(1999, 8, 23), 8, D(1993, 1, 11));
        var smack = Weekly("Thursday Show", "72", 1, D(1999, 8, 26), 8, D(1999, 8, 26), (e, aired) => e >= 4 ? D(1994, 1, 3).AddDays(7 * e) : aired);
        var f = await _w.Create("Wrestling", raw.Series, smack.Series);
        f = await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => _w.Views.UpdateView(d, d.Views[0].Id, new UpdateViewRequest(null, null, ViewOrdering.Chronological)));
        return (f, raw.Episodes, smack.Episodes);
    }

    private static DraftOperation Fix(FranchiseView view, DateRow row, DateOnly? date)
        => new() { Op = "setEntryOverride", ViewId = view.Id, NodeId = row.NodeId, Season = row.Kind == "Episode" ? row.Season : null, Episode = row.Kind == "Episode" ? row.OverrideEpisode : null,
            Date = date?.ToDateTime(TimeOnly.MinValue), Hidden = false };

    private IReadOnlyList<DateRow> Rows(StoredFranchise f, IReadOnlyList<DraftOperation>? ops = null, Guid? user = null)
    {
        var draft = ops is null ? f.Document : _drafts.Apply(f.Document, ops, _ => true, false).Document;
        return _dates.Analyze(user ?? Admin, f.Document, draft, f.Document.Views[0].Id);
    }

    private async Task<StoredFranchise> Save(StoredFranchise f, IReadOnlyList<DraftOperation> ops)
        => await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d =>
        {
            var applied = _drafts.Apply(d, ops, _ => true, false);
            Assert.Empty(applied.Failures);
            return applied.Document;
        });

    [Fact]
    public async Task TheWrestlingShapedFixtureIsDiagnosedWithReasonsAndSuggestions()
    {
        var (f, raw, smack) = await Wrestling();
        var rows = Rows(f);
        Assert.Equal(16, rows.Count);
        var byItem = rows.ToDictionary(r => r.ItemId);

        // The five episodes with the other programme's dates: before their series' premiere, at odds with their file names, and the first one goes backwards.
        foreach (var id in smack.Skip(3))
        {
            var r = byItem[id];
            Assert.Contains(r.Warnings, w => w.Code == "BeforeSeriesPremiere" && w.Message.Contains("1999-08-26", StringComparison.Ordinal));
            Assert.Contains(r.Warnings, w => w.Code == "FilenameMismatch");
            Assert.Equal(FilenameDateStatus.Found, r.FileDate);
            Assert.True(r.HasSuggestion);
            Assert.Equal(DateSource.Jellyfin, r.Source);
        }

        Assert.Contains(byItem[smack[3]].Warnings, w => w.Code == "Reversal");
        Assert.DoesNotContain(byItem[smack[4]].Warnings, w => w.Code == "Reversal");  // the run continues in order; only its start goes backwards

        // Everything else is clean: correct metadata is never flagged.
        Assert.All(raw.Concat(smack.Take(3)).Select(id => byItem[id]), r => Assert.Empty(r.Warnings));

        var report = _dates.Report(Admin, f.Document, f.Document, f.Document.Views[0].Id, new DateQuery());
        Assert.Equal(new DateSummary(16, 16, 0, 0, 0, 0, 5, 5, 0, 0, 0, 0), report.Summary);
        Assert.Equal(5, _dates.Report(Admin, f.Document, f.Document, f.Document.Views[0].Id, new DateQuery("suspicious")).Total);
        Assert.Equal(2, report.Series.Count);

        // No directory reaches the answer: only bare file names.
        Assert.All(rows, r => Assert.DoesNotContain("/", r.FileName ?? string.Empty, StringComparison.Ordinal));
        Assert.All(rows, r => Assert.DoesNotContain("media", r.FileName ?? string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ApplyingTheSuggestionsInterleavesTwoWeeklyProgrammesAndThePreviewIsWhatSaveProduces()
    {
        var (f, raw, smack) = await Wrestling();
        var view = f.Document.Views[0];
        var before = await _w.Browser.TimelineAsync(Admin, f.Document.Id, view.Id, TimelineOrder.Chronological, 0, 100);   // cached now
        var manualBefore = await _w.Browser.TimelineAsync(Admin, f.Document.Id, view.Id, TimelineOrder.Manual, 0, 100);
        var ops = Rows(f).Where(r => r.HasSuggestion).Select(r => Fix(view, r, r.Suggested)).ToList();
        Assert.Equal(5, ops.Count);

        var preview = Rows(f, ops);
        var expected = raw.Zip(smack).SelectMany(p => new[] { p.First, p.Second }).ToList();   // Monday, Thursday, Monday, Thursday...
        Assert.Equal(expected, preview.Select(r => r.ItemId).ToList());
        Assert.All(preview, r => Assert.Empty(r.Warnings));                     // no warning remains
        Assert.Equal(5, preview.Count(r => r.Changed));
        Assert.Contains(preview, r => r.Moved && r.StoredPosition != r.Position);
        var report = _dates.Report(Admin, f.Document, _drafts.Apply(f.Document, ops, _ => true, false).Document, view.Id, new DateQuery("changed"));
        Assert.Equal(5, report.Total);
        Assert.Equal(5, report.Summary.Overridden);

        // Nothing was written by the preview.
        Assert.Equal(f.ETag, (await _w.Store.GetAsync(f.Document.Id))!.ETag);

        var saved = await Save(f, ops);
        var after = await _w.Browser.TimelineAsync(Admin, f.Document.Id, view.Id, TimelineOrder.Chronological, 0, 100);
        Assert.Equal(expected, after.Items.Select(e => e.Item!.Id).ToList());                      // the cache followed the save at once
        Assert.NotEqual(before.Revision, after.Revision);
        Assert.Equal(before.Items.Select(e => e.Item!.Id).Order(), after.Items.Select(e => e.Item!.Id).Order());   // the same original items play
        Assert.All(after.Items.Where(e => smack.Skip(3).Contains(e.Item!.Id)), e => Assert.Equal(DateSource.Override, e.DateSource));
        var manualAfter = await _w.Browser.TimelineAsync(Admin, f.Document.Id, view.Id, TimelineOrder.Manual, 0, 100);
        Assert.Equal(manualBefore.Items.Select(e => e.Item!.Id), manualAfter.Items.Select(e => e.Item!.Id));   // the manual order is untouched

        // The stored rows now match the preview.
        Assert.Equal(preview.Select(r => (r.ItemId, r.Effective)), Rows(saved).Select(r => (r.ItemId, r.Effective)));

        // Jellyfin's dates were never changed (the fake would show it), and the overrides sit in the franchise document only.
        Assert.Equal(D(1994, 1, 3).AddDays(28), _w.Users.Dates[smack[3]]);
        Assert.Equal(5, saved.Document.Views[0].EntryOverrides.Count(o => o.Date is not null));
    }

    [Fact]
    public async Task PartialApplicationAndSelectiveRevertTouchOnlyTheChosenEntries()
    {
        var (f, _, smack) = await Wrestling();
        var view = f.Document.Views[0];
        var rows = Rows(f).ToDictionary(r => r.ItemId);
        var original = Rows(f).Select(r => r.Name).ToList();
        f = await Save(f, [Fix(view, rows[smack[3]], rows[smack[3]].Suggested), Fix(view, rows[smack[4]], rows[smack[4]].Suggested)]);
        var now = Rows(f).ToDictionary(r => r.ItemId);
        Assert.Equal(DateSource.Override, now[smack[3]].Source);
        Assert.Equal(DateSource.Override, now[smack[4]].Source);
        Assert.Equal(DateSource.Jellyfin, now[smack[5]].Source);
        Assert.Equal(3, now.Values.Count(r => r.Warnings.Any(w => w.Level == "warning")));

        // Revert one: back to Jellyfin's date, the other correction stays.
        f = await Save(f, [Fix(view, now[smack[3]], null)]);
        now = Rows(f).ToDictionary(r => r.ItemId);
        Assert.Equal(DateSource.Jellyfin, now[smack[3]].Source);
        Assert.Equal(O(1994, 1, 31), now[smack[3]].Effective);
        Assert.Equal(DateSource.Override, now[smack[4]].Source);
        Assert.Single(f.Document.Views[0].EntryOverrides);

        // Revert all: the stored order is exactly the original one again.
        f = await Save(f, [Fix(view, now[smack[4]], null)]);
        Assert.Empty(f.Document.Views[0].EntryOverrides);
        Assert.Equal(original, Rows(f).Select(r => r.Name).ToList());
    }

    [Fact]
    public async Task AnExistingManualOverrideIsReportedAndStaysUnlessChosen()
    {
        var (f, _, smack) = await Wrestling();
        var view = f.Document.Views[0];
        var r6 = Rows(f).Single(r => r.ItemId == smack[5]);
        f = await Save(f, [Fix(view, r6, O(1999, 10, 1))]);   // the administrator's own date, one day off the file name

        var report = _dates.Report(Admin, f.Document, f.Document, view.Id, new DateQuery("suggested"));
        var match = report.Matches.Single(m => m.ItemId == smack[5]);
        Assert.Equal(O(1999, 10, 1), match.Override);           // the client sees it is overridden and must ask before replacing it
        Assert.Equal(O(1999, 9, 30), match.Suggested);
        var row = Rows(f).Single(r => r.ItemId == smack[5]);
        Assert.DoesNotContain(row.Warnings, w => w.Level == "warning");   // an override is the administrator's decision: never flagged

        // Applying "suggestions to entries without an override" leaves it alone.
        var ops = Rows(f).Where(r => r.HasSuggestion && r.Override is null).Select(r => Fix(view, r, r.Suggested)).ToList();
        Assert.Equal(4, ops.Count);
        f = await Save(f, ops);
        Assert.Equal(O(1999, 10, 1), Rows(f).Single(r => r.ItemId == smack[5]).Override);
    }

    [Fact]
    public async Task AStaleETagIsRefusedAndNothingIsWritten()
    {
        var (f, _, smack) = await Wrestling();
        var view = f.Document.Views[0];
        var row = Rows(f).Single(r => r.ItemId == smack[3]);
        var other = await Save(f, [Fix(view, row, O(2001, 1, 1))]);   // someone else saved first
        var bytes = await File.ReadAllBytesAsync(_w.MainFile(f.Document.Id));
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Save(f, [Fix(view, row, row.Suggested)]));
        Assert.Equal(FranchiseError.PreconditionFailed, ex.Error);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(_w.MainFile(f.Document.Id)));
        Assert.Equal(other.ETag, (await _w.Store.GetAsync(f.Document.Id))!.ETag);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_w.MainFile(f.Document.Id))!, "*.tmp*"));   // atomic write: no partial file left
    }

    [Fact]
    public async Task CorrectionsSurviveARestartOfTheServer()
    {
        var (f, _, smack) = await Wrestling();
        var row = Rows(f).Single(r => r.ItemId == smack[3]);
        await Save(f, [Fix(f.Document.Views[0], row, row.Suggested)]);
        var reopened = await _w.NewStore().GetAsync(f.Document.Id);   // a new store reads the file as a restarted server would
        var browser = new ViewBrowser(_w.NewStore(), _w.Resolver, _w.Users);
        var after = new DateDiagnostics(browser, _w.Users).Analyze(Admin, reopened!.Document, reopened.Document, reopened.Document.Views[0].Id).Single(r => r.ItemId == smack[3]);
        Assert.Equal(DateSource.Override, after.Source);
        Assert.Equal(O(1999, 9, 16), after.Effective);
    }

    [Fact]
    public async Task HiddenEntriesAnchorsAndRestrictedUsersAreRespected()
    {
        var (f, raw, smack) = await Wrestling();
        var film = _w.Library.Add("The Film", MediaKind.Movie, ids: ("Tmdb", "f1"));
        _w.Users.Visible.Add(film.Id);
        _w.Users.Names[film.Id] = "The Film";
        _w.Users.Files[film.Id] = "/movies/The Film (1999)/The Film (1999) 1080p.mkv";   // a release year is not a date
        var view = f.Document.Views[0].Id;
        f = await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => _w.Views.AddNode(d, view,
            new AddNodeRequest("item", film.Id, null, null, null, null, null, null, _w.Users.SeriesOfEpisode[raw[0]].Series, 7, 2, AnchorPlacement.After), _ => true));
        var rawNode = f.Document.Views[0].Nodes[0].Id;
        f = await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => _w.Views.SetEntryOverride(d, view, new SetEntryOverrideRequest(rawNode, 7, 3, null, true)));   // hidden

        var rows = Rows(f);
        Assert.DoesNotContain(rows, r => r.ItemId == raw[2]);                    // a hidden entry is not diagnosed (it is not in the timeline)
        var filmRow = rows.Single(r => r.ItemId == film.Id);
        Assert.Equal("Item", filmRow.Kind);
        Assert.True(filmRow.Correctable);
        Assert.Equal(FilenameDateStatus.None, filmRow.FileDate);
        Assert.Contains(filmRow.Warnings, w => w.Code == "MissingDate");          // no date: it inherits the anchor's
        Assert.Equal(DateSource.Inherited, filmRow.Source);

        // A date for the anchored film moves it in Chronological only; the hidden entry stays hidden, the manual order is unchanged.
        var manual = (await _w.Browser.TimelineAsync(Admin, f.Document.Id, view, TimelineOrder.Manual, 0, 100)).Items.Select(e => e.Item!.Id).ToList();
        f = await Save(f, [Fix(f.Document.Views[0], filmRow, O(1999, 10, 20))]);
        var chrono = Rows(f);
        Assert.Equal(film.Id, chrono[^1].ItemId);
        Assert.DoesNotContain(chrono, r => r.ItemId == raw[2]);
        Assert.Equal(manual, (await _w.Browser.TimelineAsync(Admin, f.Document.Id, view, TimelineOrder.Manual, 0, 100)).Items.Select(e => e.Item!.Id).ToList());
        Assert.Contains(f.Document.Views[0].EntryOverrides, o => o.Hidden && o.Key == new EntryKey(rawNode, 7, 3));

        // A user who cannot see the second programme gets none of its rows, names or file names.
        _w.Users.Visible.ExceptWith(smack.Append(_w.Users.SeriesOfEpisode[smack[0]].Series));
        var limited = Rows(f, user: Guid.NewGuid());
        Assert.DoesNotContain(limited, r => smack.Contains(r.ItemId) || r.Series == "Thursday Show" || (r.FileName ?? string.Empty).Contains("Thursday", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LegitimateExceptionsAreNotFlaggedAndUncorrectableEntriesAreNamed()
    {
        var special = Guid.NewGuid();
        var unnumbered = Guid.NewGuid();
        var show = Weekly("Anthology", "80", 1, D(2010, 1, 4), 6, D(2010, 1, 4), (e, aired) => e == 6 ? aired.AddDays(9) : aired, (_, _) => null);   // a delayed broadcast: 4 days late, no warning
        var year = Weekly("Yearly", "81", 2005, D(2005, 3, 1), 4, D(2003, 3, 1), (e, aired) => e == 4 ? D(2009, 1, 1) : aired);
        var reversed = Weekly("Backwards", "82", 1, D(2000, 1, 1), 5, D(1999, 1, 1), (e, _) => D(2000, 1, 1).AddDays(60 * (6 - e)));   // a season ordered on purpose
        var keys = _w.Users.Indexes[show.Series.Id];
        var specialSeason = Guid.NewGuid();
        keys.Add(new EpisodeKey(special, specialSeason, 0, 1, D(2005, 1, 1)));        // a special predating the series
        keys.Add(new EpisodeKey(unnumbered, specialSeason, 0, null, D(2010, 6, 1)));  // no episode number
        _w.Users.SeasonsOf[show.Series.Id].Add(new BaseItemDto { Id = specialSeason, Name = "Specials", IndexNumber = 0 });
        _w.Users.Dates[special] = D(2005, 1, 1);
        _w.Users.Dates[unnumbered] = D(2010, 6, 1);
        foreach (var id in new[] { special, unnumbered }) { _w.Users.Visible.Add(id); _w.Users.SeriesOfEpisode[id] = (show.Series.Id, "Anthology"); _w.Users.Names[id] = "Special"; }
        var f = await _w.Create("Mixed", show.Series, year.Series, reversed.Series);

        var rows = Rows(f).ToDictionary(r => r.ItemId);
        Assert.Empty(rows[special].Warnings);
        Assert.All(show.Episodes.Select(id => rows[id]), r => Assert.Empty(r.Warnings));
        Assert.All(reversed.Episodes.Select(id => rows[id]), r => Assert.DoesNotContain(r.Warnings, w => w.Code is "Reversal" or "OutOfStep"));
        Assert.Contains(rows[year.Episodes[3]].Warnings, w => w.Code == "SeasonYearMismatch" && w.Message.Contains("2005", StringComparison.Ordinal));
        Assert.All(year.Episodes.Take(3).Select(id => rows[id]), r => Assert.Empty(r.Warnings));
        Assert.False(rows[unnumbered].Correctable);
        Assert.Equal("It has no episode number.", rows[unnumbered].NotCorrectable);
        Assert.Equal(1, _dates.Report(Admin, f.Document, f.Document, f.Document.Views[0].Id, new DateQuery("uncorrectable")).Total);
    }

    [Fact]
    public async Task MissingDatesOutliersAndDateOnlySemantics()
    {
        // Episode 3 has no date (inherits episode 2's); episode 5 is one misdated episode between correct neighbours; episode 6 is stored late in the UTC day.
        var s = Weekly("Daily", "90", 1, D(2020, 1, 6), 8, D(2020, 1, 6), (e, aired) => e switch { 3 => null, 5 => D(2012, 5, 5), 6 => aired.AddHours(23).AddMinutes(30), _ => aired }, (e, aired) => e == 7 ? $"Daily 1x07 {aired:dd.MM.yyyy}.mkv" : null);
        var f = await _w.Create("Daily", s.Series);
        var rows = Rows(f).ToDictionary(r => r.ItemId);
        Assert.Equal(DateSource.Inherited, rows[s.Episodes[2]].Source);
        Assert.Contains(rows[s.Episodes[2]].Warnings, w => w.Code == "MissingDate" && w.Message.Contains("2020-01-13", StringComparison.Ordinal));
        Assert.Contains(rows[s.Episodes[4]].Warnings, w => w.Code == "OutOfStep");
        Assert.DoesNotContain(rows[s.Episodes[5]].Warnings, w => w.Code == "Reversal");   // the outlier is not used as the reference for its successor
        Assert.Equal(O(2020, 2, 10), rows[s.Episodes[5]].Original);                        // the stored day, not shifted by any time zone
        Assert.Equal(FilenameDateStatus.Ambiguous, rows[s.Episodes[6]].FileDate);
        Assert.Contains(rows[s.Episodes[6]].Warnings, w => w.Code == "FilenameAmbiguous" && w.Level == "review");
        Assert.Null(rows[s.Episodes[6]].Suggested);
        var report = _dates.Report(Admin, f.Document, f.Document, f.Document.Views[0].Id, new DateQuery());
        Assert.Equal(1, report.Summary.Missing);
        Assert.Equal(1, report.Summary.Inherited);
        Assert.Equal(1, report.Summary.Review);

        // An override written as a date sorts on that day in every time zone of the server.
        var row = rows[s.Episodes[4]];
        f = await Save(f, [Fix(f.Document.Views[0], row, O(2020, 2, 3))]);
        var fixedRow = Rows(f).Single(r => r.ItemId == row.ItemId);
        Assert.Equal(O(2020, 2, 3), fixedRow.Effective);
        Assert.Equal(4, fixedRow.Position);
        Assert.Equal("2020-02-03T00:00:00", f.Document.Views[0].EntryOverrides[0].Date!.Value.ToString("s", CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task SearchFilterAndPagingOverAFranchiseOfPokemonSize()
    {
        // 1,300 episodes over 26 seasons; every tenth one misdated, every seventh with no date, files named with ISO dates.
        var series = _w.Series("Big", "99");
        _w.Users.Visible.Add(series.Id);
        _w.Users.Dates[series.Id] = D(1997, 4, 1);
        var keys = new List<EpisodeKey>();
        var seasons = new List<BaseItemDto>();
        for (var season = 1; season <= 26; season++)
        {
            var seasonId = Guid.NewGuid();
            seasons.Add(new BaseItemDto { Id = seasonId, IndexNumber = season, Name = $"Season {season}" });
            for (var e = 1; e <= 50; e++)
            {
                var id = Guid.NewGuid();
                var n = ((season - 1) * 50) + e;
                var aired = D(1997, 4, 1).AddDays(7 * n);
                DateTime? date = n % 7 == 0 ? null : n % 10 == 0 ? aired.AddYears(-5) : aired;
                keys.Add(new EpisodeKey(id, seasonId, season, e, date));
                _w.Users.Visible.Add(id);
                _w.Users.Names[id] = $"Episode {n}";
                _w.Users.SeriesOfEpisode[id] = (series.Id, "Big");
                _w.Users.Files[id] = $"/tv/Big/Big - S{season:00}E{e:00} - {aired:yyyy-MM-dd} - 1080p.mkv";
                if (date is { } d) { _w.Users.Dates[id] = d; }
            }
        }

        _w.Users.SeasonsOf[series.Id] = seasons;
        _w.Users.Indexes[series.Id] = keys;
        var f = await _w.Create("Big", series);
        var view = f.Document.Views[0].Id;
        _dates.Report(Admin, f.Document, f.Document, view, new DateQuery());   // warm-up

        var watch = Stopwatch.StartNew();
        var all = _dates.Report(Admin, f.Document, f.Document, view, new DateQuery(Limit: 50));
        var stored = watch.ElapsedMilliseconds;
        Assert.Equal(1300, all.Summary.Total);
        Assert.Equal(1300 / 7, all.Summary.Missing);
        Assert.Equal(1300 / 7, all.Summary.Inherited);
        Assert.Equal(50, all.Rows.Count);
        Assert.Equal(1300, all.Matches.Count);
        Assert.InRange(all.Summary.Suggestions, 1300 / 10, 1300 / 10 + 1300 / 7 + 1);   // the misdated ones, and the undated ones (their file has a date)

        var page = _dates.Report(Admin, f.Document, f.Document, view, new DateQuery("suggested", null, series.Id, 3, 5, 5));
        Assert.All(page.Rows, r => Assert.Equal(3, r.Season));
        Assert.Equal(5, page.Rows.Count);
        Assert.Equal(page.Matches.Skip(5).Take(5).Select(m => m.ItemId), page.Rows.Select(r => r.ItemId));
        Assert.Single(_dates.Report(Admin, f.Document, f.Document, view, new DateQuery(Search: "s12e7")).Rows);
        Assert.Single(_dates.Report(Admin, f.Document, f.Document, view, new DateQuery(Search: "Episode 1234")).Rows);

        // A draft that fixes every suggestion, previewed against the stored franchise (two timelines built).
        var ops = _dates.Analyze(Admin, f.Document, f.Document, view).Where(r => r.HasSuggestion).Select(r => Fix(f.Document.Views[0], r, r.Suggested)).ToList();
        var draft = _drafts.Apply(f.Document, ops, _ => true, false);
        Assert.Empty(draft.Failures);
        watch.Restart();
        var previewed = _dates.Report(Admin, f.Document, draft.Document, view, new DateQuery("changed"));
        var preview = watch.ElapsedMilliseconds;
        Assert.Equal(ops.Count, previewed.Total);
        Assert.Equal(0, _dates.Report(Admin, f.Document, draft.Document, view, new DateQuery("suspicious")).Total);
        Console.WriteLine($"PERF942 1300 entries: report {stored} ms, draft preview with {ops.Count} corrections {preview} ms");
        Assert.InRange(stored, 0, 3000);
        Assert.InRange(preview, 0, 5000);
    }

    // ---- Review (0.7.1.0): concurrent drafts of the Dates tab and the Viewing orders editor, other views, the draft limit, dates in film titles.

    [Fact]
    public async Task AStaleOrdersDraftNeverOverwritesSavedDatesAndOtherViewsAreUntouched()
    {
        var (f, _, smack) = await Wrestling();
        f = await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => _w.Views.CreateView(d, new CreateViewRequest("Second", null, d.Views[0].Id, ViewOrdering.Chronological)));
        var a = f.Document.Views[0];
        var b = f.Document.Views[1];
        f = await Save(f, [Fix(b, _dates.Analyze(Admin, f.Document, f.Document, b.Id).Single(r => r.ItemId == smack[0]), O(1990, 1, 1))]);   // the other view (its own nodes) has a date of its own
        var bBefore = System.Text.Json.JsonSerializer.Serialize(f.Document.Views[1]);
        var start = f;   // both editors open on this version

        // The Dates tab saves first.
        var rows = Rows(start);
        var dates = rows.Where(r => r.HasSuggestion && r.Kind == "Episode").Select(r => Fix(a, r, r.Suggested)).ToList();
        Assert.True(dates.Count >= 5);
        var saved = await Save(start, dates);
        Assert.Equal(bBefore, System.Text.Json.JsonSerializer.Serialize(saved.Document.Views[1]));   // a correction in one order never touches another
        var bytes = await File.ReadAllBytesAsync(_w.MainFile(f.Document.Id));

        // The Viewing orders editor, still on the old version, saves a move: refused, and the saved dates stay exactly as they are.
        var move = new DraftOperation { Op = "moveNode", ViewId = a.Id, NodeId = a.Nodes[1].Id, ParentGroupId = null, Index = 0 };
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Save(start, [move]));
        Assert.Equal(FranchiseError.PreconditionFailed, ex.Error);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(_w.MainFile(f.Document.Id)));
        Assert.Equal(dates.Count, (await _w.Store.GetAsync(f.Document.Id))!.Document.Views[0].EntryOverrides.Count);

        // Reapplied on the latest version (the editor's rebase), the move saves and the dates are kept.
        var both = await Save(saved, [move]);
        Assert.Equal(saved.Document.Views[0].EntryOverrides, both.Document.Views[0].EntryOverrides);
        Assert.Equal(a.Nodes[1].Id, both.Document.Views[0].Nodes[0].Id);

        // And the other way round: a stale dates draft after an orders save is refused too.
        ex = await Assert.ThrowsAsync<FranchiseException>(() => Save(saved, [Fix(a, rows.Single(r => r.ItemId == smack[4]), null)]));
        Assert.Equal(FranchiseError.PreconditionFailed, ex.Error);
        Assert.Equal(both.ETag, (await _w.Store.GetAsync(f.Document.Id))!.ETag);
    }

    [Fact]
    public async Task ADraftOverTheLimitIsRefusedWholeAndWritesNothing()
    {
        var (f, _, smack) = await Wrestling();
        var row = Rows(f).Single(r => r.ItemId == smack[3]);
        var bytes = await File.ReadAllBytesAsync(_w.MainFile(f.Document.Id));
        var big = Enumerable.Range(0, DraftService.MaxOperations + 1).Select(i => Fix(f.Document.Views[0], row, O(2000, 1, 1).AddDays(i))).ToList();
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Save(f, big));
        Assert.Equal(FranchiseError.Invalid, ex.Error);
        Assert.Contains("at most 1000", ex.Message, StringComparison.Ordinal);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(_w.MainFile(f.Document.Id)));
        Assert.Equal(f.ETag, (await _w.Store.GetAsync(f.Document.Id))!.ETag);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_w.MainFile(f.Document.Id))!, "*.tmp*"));
        Assert.Single(Rows(f, big.Take(DraftService.MaxOperations).ToList()), r => r.ItemId == smack[3] && r.Override == O(2000, 1, 1).AddDays(999));   // 1000 is accepted
    }

    [Fact]
    public async Task ADateInAFilmsNameIsNeverSuggestedOrWarnedAbout()
    {
        var (f, raw, _) = await Wrestling();
        var film = _w.Library.Add("Pearl Harbor", MediaKind.Movie, ids: ("Tmdb", "ph"));
        _w.Users.Visible.Add(film.Id);
        _w.Users.Names[film.Id] = "Pearl Harbor";
        _w.Users.Files[film.Id] = "/movies/Pearl Harbor - December 7, 1941 (2001).mkv";
        _w.Users.Dates[film.Id] = D(2001, 5, 25);
        var view = f.Document.Views[0].Id;
        f = await _w.Store.UpdateAsync(f.Document.Id, f.ETag, d => _w.Views.AddNode(d, view,
            new AddNodeRequest("item", film.Id, null, null, null, null, null, null, _w.Users.SeriesOfEpisode[raw[0]].Series, 7, 2, AnchorPlacement.After), _ => true));

        Assert.Equal(new DateOnly(1941, 12, 7), FilenameDates.Parse(_w.Users.Files[film.Id]).Date);   // the parser alone would read the title
        var row = Rows(f).Single(r => r.ItemId == film.Id);
        Assert.Equal(FilenameDateStatus.None, row.FileDate);
        Assert.Null(row.Suggested);
        Assert.False(row.HasSuggestion);
        Assert.DoesNotContain(row.Warnings, w => w.Code.StartsWith("Filename", StringComparison.Ordinal));
        Assert.Equal("Pearl Harbor - December 7, 1941 (2001).mkv", row.FileName);   // still shown, as a bare name
        Assert.True(row.Correctable);                                                 // a date can still be set by hand
    }
}
