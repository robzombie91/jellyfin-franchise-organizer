using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;

namespace Jellyfin.Plugin.FranchiseOrganizer.Views;

/// <summary>An advisory note about an entry's date. Never acted on automatically: Jellyfin's metadata may well be right.</summary>
/// <param name="Code">Stable identifier: MissingDate, InvalidDate, BeforeSeriesPremiere, SeasonYearMismatch, OutOfStep, Reversal, LargeGap, FilenameMismatch, FilenameAmbiguous, FilenameConflict, FilenameInvalid.</param>
/// <param name="Level">warning (a date that looks wrong) or review (something to check by hand).</param>
/// <param name="Message">Why it was raised, in words.</param>
public sealed record DateWarning(string Code, string Level, string Message);

/// <summary>One entry of the chronological timeline as date diagnostics see it. Dates are date-only (the stored day, never shifted by a time zone).</summary>
/// <param name="Position">0-based chronological position in the draft (what Save would produce).</param>
/// <param name="StoredPosition">Chronological position as stored now; null if the entry is not in the stored timeline.</param>
/// <param name="ItemId">The Jellyfin item (the one that plays).</param>
/// <param name="NodeId">The node that owns the entry (the override key's node).</param>
/// <param name="Kind">Episode or Item.</param>
/// <param name="Type">Jellyfin item kind.</param>
/// <param name="Name">Title.</param>
/// <param name="Series">Series name (episodes).</param>
/// <param name="SeriesId">Series item (episodes).</param>
/// <param name="Season">Season key (episodes; the anchor's season for an anchored item).</param>
/// <param name="Episode">Episode number (episodes).</param>
/// <param name="OverrideEpisode">The episode number an override of this entry is stored under (the first number of a multi-episode file unless one exists on another number it covers).</param>
/// <param name="Original">Jellyfin's premiere date.</param>
/// <param name="OriginalValid">Whether Jellyfin's date is present and plausible (1900 to five years ahead).</param>
/// <param name="Effective">The date Chronological uses, in the draft.</param>
/// <param name="Source">Where it comes from, in the draft.</param>
/// <param name="Override">The administrator's date for this entry, in the draft.</param>
/// <param name="StoredEffective">The date Chronological uses now.</param>
/// <param name="StoredSource">Where it comes from now.</param>
/// <param name="StoredOverride">The administrator's date stored now.</param>
/// <param name="FileName">The media file's bare name (no directory).</param>
/// <param name="FileDate">What the file name holds (episodes only; films and other items are never read).</param>
/// <param name="Suggested">The date read from the file name, if exactly one.</param>
/// <param name="Candidates">Date-shaped texts in the file name.</param>
/// <param name="Correctable">Whether a date override can be stored for this entry.</param>
/// <param name="NotCorrectable">Why not.</param>
/// <param name="Warnings">Advisory notes, computed on the draft.</param>
public sealed record DateRow(int Position, int? StoredPosition, Guid ItemId, Guid NodeId, string Kind, string Type, string Name, string? Series, Guid? SeriesId, int? Season, int? Episode, int? OverrideEpisode,
    DateOnly? Original, bool OriginalValid, DateOnly? Effective, DateSource Source, DateOnly? Override, DateOnly? StoredEffective, DateSource StoredSource, DateOnly? StoredOverride,
    string? FileName, FilenameDateStatus FileDate, DateOnly? Suggested, IReadOnlyList<string> Candidates, bool Correctable, string? NotCorrectable, IReadOnlyList<DateWarning> Warnings)
{
    /// <summary>Gets a value indicating whether the draft changes this entry's stored override.</summary>
    public bool Changed => Override != StoredOverride;

    /// <summary>Gets a value indicating whether the entry's chronological position differs from the stored one.</summary>
    public bool Moved => StoredPosition != Position;

    /// <summary>Gets a value indicating whether a usable file-name date differs from the date in use.</summary>
    public bool HasSuggestion => Correctable && Suggested is not null && Suggested != Effective;
}

/// <summary>Counts over the whole timeline (not only the page or the filter), for the draft.</summary>
/// <param name="Total">Chronological entries.</param>
/// <param name="WithDate">Entries with a valid Jellyfin premiere date.</param>
/// <param name="Missing">Entries Jellyfin has no date for.</param>
/// <param name="Invalid">Entries whose Jellyfin date is implausible.</param>
/// <param name="Inherited">Entries whose date is inherited from the episode before.</param>
/// <param name="Overridden">Entries using an administrator's date.</param>
/// <param name="Suspicious">Entries with at least one warning.</param>
/// <param name="Suggestions">Entries with a usable file-name date that differs from the one in use.</param>
/// <param name="Review">Entries whose file name holds an ambiguous, conflicting or impossible date.</param>
/// <param name="Changed">Entries whose override the draft changes.</param>
/// <param name="Moved">Entries whose chronological position the draft changes.</param>
/// <param name="Uncorrectable">Entries no override can be stored for.</param>
public sealed record DateSummary(int Total, int WithDate, int Missing, int Invalid, int Inherited, int Overridden, int Suspicious, int Suggestions, int Review, int Changed, int Moved, int Uncorrectable);

/// <summary>A series of the timeline, for the series and season filters.</summary>
/// <param name="SeriesId">Series item.</param>
/// <param name="Name">Name.</param>
/// <param name="Seasons">Season keys present.</param>
public sealed record DateSeries(Guid SeriesId, string Name, IReadOnlyList<int> Seasons);

/// <summary>What a bulk action needs about one entry matching the filter (all of them, not one page).</summary>
/// <param name="ItemId">Item.</param>
/// <param name="NodeId">Override node.</param>
/// <param name="Season">Override season.</param>
/// <param name="Episode">Override episode.</param>
/// <param name="Suggested">File-name date.</param>
/// <param name="Override">The draft's override, if any.</param>
/// <param name="Correctable">Whether an override can be stored.</param>
public sealed record DateMatch(Guid ItemId, Guid NodeId, int? Season, int? Episode, DateOnly? Suggested, DateOnly? Override, bool Correctable);

/// <summary>Filters of the diagnostics list.</summary>
/// <param name="Filter">all, suspicious, missing, inherited, overridden, suggested, review, changed, moved or uncorrectable.</param>
/// <param name="Search">Title, series, file name, or an episode code (S01E05, 1x5).</param>
/// <param name="SeriesId">Only this series.</param>
/// <param name="Season">Only this season (with a series).</param>
/// <param name="StartIndex">Offset into the filtered list.</param>
/// <param name="Limit">Page size (at most 200).</param>
public sealed record DateQuery(string? Filter = null, string? Search = null, Guid? SeriesId = null, int? Season = null, int StartIndex = 0, int Limit = 50);

/// <summary>A page of date diagnostics.</summary>
/// <param name="Summary">Counts over the whole timeline.</param>
/// <param name="Series">Series for the filters.</param>
/// <param name="Total">Entries matching the filter.</param>
/// <param name="Rows">The page.</param>
/// <param name="Matches">Every entry matching the filter, compactly, for bulk actions.</param>
public sealed record DateReport(DateSummary Summary, IReadOnlyList<DateSeries> Series, int Total, IReadOnlyList<DateRow> Rows, IReadOnlyList<DateMatch> Matches);

/// <summary>
/// Date diagnostics of a view's chronological timeline (Phase 9.4.2). Reads the timeline the engine builds (unchanged), Jellyfin's dates and the media file names, and
/// reports advisory warnings and file-name suggestions. Writes nothing; corrections are ordinary entry overrides made through the draft (setEntryOverride).
/// The checks are conservative and franchise-independent; every threshold is a constant below.
/// </summary>
public sealed class DateDiagnostics
{
    /// <summary>An episode further than this before the previous one is a reversal.</summary>
    public const int ReversalDays = 30;

    /// <summary>An episode further than this outside both neighbours (which agree with each other) is out of step.</summary>
    public const int OutOfStepDays = 30;

    /// <summary>A gap longer than this between consecutive episodes of one season is reported.</summary>
    public const int GapDays = 400;

    /// <summary>A file-name date this close to Jellyfin's is treated as the same air date (time zones and late-night broadcasts).</summary>
    public const int FileToleranceDays = 1;

    /// <summary>The page size limit.</summary>
    public const int MaxLimit = 200;

    private static readonly Regex Code = new(@"^\s*s?(?<s>\d{1,4})\s*[ex]\s*(?<e>\d{1,4})\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private readonly ViewBrowser _browser;
    private readonly IUserLibrary _library;

    /// <summary>Initializes a new instance of the <see cref="DateDiagnostics"/> class.</summary>
    /// <param name="browser">The timeline engine as users get it.</param>
    /// <param name="library">User-scoped library.</param>
    public DateDiagnostics(ViewBrowser browser, IUserLibrary library)
    {
        _browser = browser;
        _library = library;
    }

    /// <summary>Diagnostics of the draft, compared with the stored franchise, filtered and paged.</summary>
    /// <param name="user">The administrator (their library access applies).</param>
    /// <param name="stored">The franchise as stored.</param>
    /// <param name="draft">The franchise with the draft applied (the stored one if there is no draft).</param>
    /// <param name="viewId">View.</param>
    /// <param name="query">Filter and page.</param>
    /// <returns>The report.</returns>
    public DateReport Report(Guid user, FranchiseDocument stored, FranchiseDocument draft, Guid viewId, DateQuery query)
    {
        var rows = Analyze(user, stored, draft, viewId);
        var summary = new DateSummary(rows.Count, rows.Count(r => r.OriginalValid), rows.Count(r => r.Original is null), rows.Count(r => r.Original is not null && !r.OriginalValid),
            rows.Count(r => r.Source == DateSource.Inherited), rows.Count(r => r.Source == DateSource.Override), rows.Count(r => r.Warnings.Any(w => w.Level == "warning")),
            rows.Count(r => r.HasSuggestion), rows.Count(r => r.FileDate is FilenameDateStatus.Ambiguous or FilenameDateStatus.Conflict or FilenameDateStatus.Invalid),
            rows.Count(r => r.Changed), rows.Count(r => r.Moved), rows.Count(r => !r.Correctable));
        var series = rows.Where(r => r.SeriesId is not null).GroupBy(r => r.SeriesId!.Value)
            .Select(g => new DateSeries(g.Key, g.First().Series ?? string.Empty, g.Select(r => r.Season ?? -1).Distinct().OrderBy(TimelineEngine.SeasonOrder).ToList()))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var filtered = rows.Where(r => Matches(r, query)).ToList();
        var limit = Math.Clamp(query.Limit, 1, MaxLimit);
        var page = filtered.Skip(Math.Max(0, query.StartIndex)).Take(limit).ToList();
        var matches = filtered.Select(r => new DateMatch(r.ItemId, r.NodeId, r.Kind == nameof(EntryKind.Episode) ? r.Season : null, r.Kind == nameof(EntryKind.Episode) ? r.OverrideEpisode : null, r.Suggested, r.Override, r.Correctable)).ToList();
        return new DateReport(summary, series, filtered.Count, page, matches);
    }

    /// <summary>Every row of the draft's chronological timeline, with warnings. Exposed for tests.</summary>
    /// <param name="user">User.</param>
    /// <param name="stored">Stored franchise.</param>
    /// <param name="draft">Draft franchise.</param>
    /// <param name="viewId">View.</param>
    /// <returns>Rows in chronological order.</returns>
    public IReadOnlyList<DateRow> Analyze(Guid user, FranchiseDocument stored, FranchiseDocument draft, Guid viewId)
    {
        var draftView = draft.Views.FirstOrDefault(v => v.Id == viewId) ?? throw new FranchiseException(FranchiseError.NotFound, "Viewing order not found.");
        var (entries, _) = _browser.EntriesOf(user, draft, draftView, TimelineOrder.Chronological);
        IReadOnlyList<TimelineEntry> before = entries;
        var storedView = stored.Views.FirstOrDefault(v => v.Id == viewId);
        if (!ReferenceEquals(stored, draft) && storedView is not null) { before = _browser.EntriesOf(user, stored, storedView, TimelineOrder.Chronological).Entries; }

        var facts = _library.DateFactsOf(user, entries.Select(e => e.ItemId).ToList());
        var seriesFacts = _library.DateFactsOf(user, facts.Values.Select(f => f.SeriesId).OfType<Guid>().Distinct().ToList());
        var storedAt = new Dictionary<Guid, (int Index, TimelineEntry Entry)>();
        for (var i = 0; i < before.Count; i++) { storedAt.TryAdd(before[i].ItemId, (i, before[i])); }
        var draftOverrides = draftView.EntryOverrides.ToDictionary(o => o.Key);
        var storedOverrides = (storedView?.EntryOverrides ?? []).ToDictionary(o => o.Key);

        var rows = new List<Work>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var f = facts.GetValueOrDefault(e.ItemId);
            var episode = e.Kind == EntryKind.Episode;
            // File-name dates are read for episodes only: a date in a film's name is usually its title ("December 7th, 1941"), not its release date.
            var file = episode ? FilenameDates.Parse(f?.FileName) : FilenameDate.Nothing;
            var (key, over) = OverrideFor(draftOverrides, e, f);
            var (_, storedOver) = OverrideFor(storedOverrides, e, f);
            storedAt.TryGetValue(e.ItemId, out var then);
            string? why = !episode ? null : e.Episode is null ? "It has no episode number." : e.SeasonKey is < 0 ? "Its season has no number." : null;
            rows.Add(new Work
            {
                Index = i, Entry = e, Facts = f, File = file, OverrideKey = key, Override = Day(over?.Date), StoredOverride = Day(storedOver?.Date), StoredIndex = then.Entry is null ? null : then.Index,
                StoredEffective = then.Entry is null ? null : Day(then.Entry.Date), StoredSource = then.Entry?.Source ?? DateSource.None, NotCorrectable = why,
                Original = Day(f?.PremiereDate), Effective = Day(e.Date)
            });
        }

        Warn(rows, seriesFacts);
        return rows.Select(w => new DateRow(w.Index, w.StoredIndex, w.Entry.ItemId, w.Entry.NodeId, w.Entry.Kind.ToString(), w.Facts?.Type ?? "Unknown", w.Facts?.Name ?? "(unavailable)", w.Facts?.SeriesName,
            w.Facts?.SeriesId, w.Entry.SeasonKey, w.Entry.Episode, w.OverrideKey?.Episode ?? w.Entry.Episode, w.Original, Plausible(w.Original), w.Effective, w.Entry.Source, w.Override,
            w.StoredEffective, w.StoredSource, w.StoredOverride, w.Facts?.FileName, w.File.Status, w.File.Date, w.File.Candidates, w.NotCorrectable is null, w.NotCorrectable, w.Warnings)).ToList();
    }

    /// <summary>Whether a Jellyfin date is plausible as an air date: present, from 1900, and at most five years ahead.</summary>
    /// <param name="date">Date.</param>
    /// <returns>True if plausible.</returns>
    public static bool Plausible(DateOnly? date) => date is { } d && d.Year >= 1900 && d <= DateOnly.FromDateTime(DateTime.UtcNow).AddYears(5);

    // The stored day as written, never converted between time zones.
    private static DateOnly? Day(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private static string Text(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "no date";

    private static string Label(Work w) => w.Entry.Episode is { } e ? $"S{w.Entry.SeasonKey}E{e}" : w.Facts?.Name ?? "the entry";

    // The override that applies, by the engine's own rule (TimelineEngine.OverrideOf), and its key.
    private static (EntryKey? Key, EntryOverride? Override) OverrideFor(IReadOnlyDictionary<EntryKey, EntryOverride> overrides, TimelineEntry e, DateFacts? facts)
    {
        if (e.Kind == EntryKind.Item)
        {
            var key = new EntryKey(e.NodeId, null, null);
            return (key, overrides.GetValueOrDefault(key));
        }

        if (e.Episode is null || e.SeasonKey is not { } season) { return (null, null); }
        var found = TimelineEngine.OverrideOf(overrides, e.NodeId, season, new EpisodeKey(e.ItemId, Guid.Empty, season, e.Episode, null, facts?.EpisodeEnd));
        return found is null ? (new EntryKey(e.NodeId, season, e.Episode), null) : (found.Key, found);
    }

    private static bool Matches(DateRow r, DateQuery q)
    {
        var keep = (q.Filter ?? "all").ToLowerInvariant() switch
        {
            "suspicious" => r.Warnings.Any(w => w.Level == "warning"),
            "missing" => r.Original is null || !r.OriginalValid,
            "inherited" => r.Source == DateSource.Inherited,
            "overridden" => r.Source == DateSource.Override,
            "suggested" => r.HasSuggestion,
            "review" => r.FileDate is FilenameDateStatus.Ambiguous or FilenameDateStatus.Conflict or FilenameDateStatus.Invalid,
            "changed" => r.Changed,
            "moved" => r.Moved,
            "uncorrectable" => !r.Correctable,
            _ => true
        };
        if (!keep) { return false; }
        if (q.SeriesId is { } series && r.SeriesId != series) { return false; }
        if (q.SeriesId is not null && q.Season is { } season && r.Season != season) { return false; }
        if (string.IsNullOrWhiteSpace(q.Search)) { return true; }

        var text = q.Search.Trim();
        var code = Code.Match(text);
        if (code.Success)
        {
            var s = int.Parse(code.Groups["s"].Value, CultureInfo.InvariantCulture);
            var e = int.Parse(code.Groups["e"].Value, CultureInfo.InvariantCulture);
            return r.Kind == nameof(EntryKind.Episode) && r.Season == s && r.Episode == e;
        }

        return Contains(r.Name, text) || Contains(r.Series, text) || Contains(r.FileName, text);
    }

    private static bool Contains(string? hay, string needle) => hay is not null && CultureInfo.InvariantCulture.CompareInfo.IndexOf(hay, needle, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static void Warn(List<Work> rows, IReadOnlyDictionary<Guid, DateFacts> series)
    {
        foreach (var w in rows)
        {
            var decided = w.Entry.Source == DateSource.Override; // the administrator's own date: no date warning

            if (!decided && w.Original is null)
            {
                w.Warnings.Add(new DateWarning("MissingDate", "warning", w.Entry.Source == DateSource.Inherited
                    ? $"Jellyfin has no premiere date for this entry. Chronological uses {Text(w.Effective)}, inherited from the neighbouring episode of the same series."
                    : "Jellyfin has no premiere date for this entry. Chronological places it after every dated entry."));
            }
            else if (!decided && !Plausible(w.Original))
            {
                w.Warnings.Add(new DateWarning("InvalidDate", "warning", $"Jellyfin's premiere date {Text(w.Original)} is not a plausible air date (before 1900 or more than five years ahead). Chronological still uses it."));
            }

            switch (w.File.Status)
            {
                case FilenameDateStatus.Ambiguous:
                    w.Warnings.Add(new DateWarning("FilenameAmbiguous", "review", $"The file name holds {string.Join(", ", w.File.Candidates)}: a numeric date whose day and month order cannot be told apart. It is not suggested; check it by hand."));
                    break;
                case FilenameDateStatus.Conflict:
                    w.Warnings.Add(new DateWarning("FilenameConflict", "review", $"The file name holds more than one date ({string.Join(", ", w.File.Candidates)}). None is suggested; check it by hand."));
                    break;
                case FilenameDateStatus.Invalid:
                    w.Warnings.Add(new DateWarning("FilenameInvalid", "review", $"The file name holds {string.Join(", ", w.File.Candidates)}, which is not a real calendar date. It is not suggested."));
                    break;
                case FilenameDateStatus.Found when !decided && w.Effective is { } eff && w.Entry.Source != DateSource.Inherited && Math.Abs(eff.DayNumber - w.File.Date!.Value.DayNumber) > FileToleranceDays:
                    w.Warnings.Add(new DateWarning("FilenameMismatch", "warning", $"The file name says {Text(w.File.Date)}; Jellyfin says {Text(eff)} ({Math.Abs(eff.DayNumber - w.File.Date!.Value.DayNumber)} days apart). One of them is probably wrong."));
                    break;
            }
        }

        // Consistency within a series: regular seasons only (season 0 holds specials and OVAs, which follow no air order), Jellyfin dates only as subjects
        // (an override is the administrator's decision; an inherited date is derived), every dated episode as a reference.
        foreach (var stream in rows.Where(w => w.Entry.Kind == EntryKind.Episode && w.Facts?.SeriesId is not null).GroupBy(w => w.Facts!.SeriesId!.Value))
        {
            var premiere = series.TryGetValue(stream.Key, out var s) && s.PremiereDate is { } p && Plausible(Day(p)) ? Day(p) : null;
            foreach (var season in stream.Where(w => w.Entry.SeasonKey is > 0).GroupBy(w => w.Entry.SeasonKey!.Value))
            {
                var list = season.Where(w => w.Effective is not null && w.Entry.Source != DateSource.Inherited && Plausible(w.Effective))
                    .OrderBy(w => w.Entry.Episode ?? int.MaxValue).ThenBy(w => w.Entry.ItemId).ToList();
                var subject = (Work w) => w.Entry.Source == DateSource.Jellyfin;
                var yearSeason = season.Key is >= 1900 and <= 2100;

                foreach (var w in list.Where(subject))
                {
                    if (premiere is { } start && w.Effective!.Value.DayNumber < start.DayNumber - 1)
                    {
                        w.Warnings.Add(new DateWarning("BeforeSeriesPremiere", "warning", $"Dated {Text(w.Effective)}, before the series' own premiere date in Jellyfin ({Text(start)}). Specials and flashbacks can predate a series; regular episodes rarely do."));
                    }

                    if (yearSeason && Math.Abs(w.Effective!.Value.Year - season.Key) > 1)
                    {
                        w.Warnings.Add(new DateWarning("SeasonYearMismatch", "warning", $"Season {season.Key} looks like a year, but the episode is dated {Text(w.Effective)}."));
                    }
                }

                // A season where most steps go backwards is ordered on purpose (or by a different numbering): no order warnings for it.
                var steps = Enumerable.Range(1, Math.Max(0, list.Count - 1)).Select(i => (Prev: list[i - 1], Cur: list[i])).ToList();
                var backwards = steps.Count(x => x.Cur.Effective!.Value.DayNumber < x.Prev.Effective!.Value.DayNumber - ReversalDays);
                if (steps.Count >= 3 && backwards * 2 > steps.Count) { continue; }

                var outliers = new HashSet<Work>();
                for (var i = 1; i < list.Count - 1; i++)
                {
                    var (prev, cur, next) = (list[i - 1].Effective!.Value.DayNumber, list[i].Effective!.Value.DayNumber, list[i + 1].Effective!.Value.DayNumber);
                    if (subject(list[i]) && prev <= next + 1 && (cur < prev - OutOfStepDays || cur > next + OutOfStepDays))
                    {
                        outliers.Add(list[i]);
                        list[i].Warnings.Add(new DateWarning("OutOfStep", "warning", $"Dated {Text(list[i].Effective)}, out of step with the episodes around it ({Label(list[i - 1])} {Text(list[i - 1].Effective)}, {Label(list[i + 1])} {Text(list[i + 1].Effective)})."));
                    }
                }

                Work? last = null;
                foreach (var w in list)
                {
                    if (outliers.Contains(w)) { continue; }
                    if (last is not null && subject(w))
                    {
                        var days = w.Effective!.Value.DayNumber - last.Effective!.Value.DayNumber;
                        if (days < -ReversalDays)
                        {
                            w.Warnings.Add(new DateWarning("Reversal", "warning", $"Dated {Text(w.Effective)}, {-days} days before the previous episode ({Label(last)}, {Text(last.Effective)}). A delayed broadcast or an unusual order can explain this."));
                        }
                        else if (days > GapDays && !yearSeason)
                        {
                            w.Warnings.Add(new DateWarning("LargeGap", "review", $"Dated {Text(w.Effective)}, {days} days after the previous episode ({Label(last)}). Long breaks happen; check it if unexpected."));
                        }
                    }

                    last = w;
                }
            }
        }
    }

    private sealed class Work
    {
        public int Index { get; init; }

        public required TimelineEntry Entry { get; init; }

        public DateFacts? Facts { get; init; }

        public required FilenameDate File { get; init; }

        public EntryKey? OverrideKey { get; init; }

        public DateOnly? Override { get; init; }

        public DateOnly? StoredOverride { get; init; }

        public int? StoredIndex { get; init; }

        public DateOnly? StoredEffective { get; init; }

        public DateSource StoredSource { get; init; }

        public string? NotCorrectable { get; init; }

        public DateOnly? Original { get; init; }

        public DateOnly? Effective { get; init; }

        public List<DateWarning> Warnings { get; } = [];
    }
}
