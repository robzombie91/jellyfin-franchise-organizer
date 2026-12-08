using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.FranchiseOrganizer.Views;

/// <summary>What a file name says about a date.</summary>
public enum FilenameDateStatus
{
    /// <summary>No date-shaped text in the name.</summary>
    None,

    /// <summary>Exactly one valid calendar date (it may be written more than once).</summary>
    Found,

    /// <summary>A numeric date whose day and month order cannot be known (02.03.2001): never guessed.</summary>
    Ambiguous,

    /// <summary>Two or more different valid dates: needs a person to decide.</summary>
    Conflict,

    /// <summary>Date-shaped text that is not a real calendar date (2001-02-29).</summary>
    Invalid
}

/// <summary>A suggestion read from a file name. Only a suggestion: nothing is ever written from it without an administrator's step and Save.</summary>
/// <param name="Status">What the name holds.</param>
/// <param name="Date">The date, when <see cref="Status"/> is <see cref="FilenameDateStatus.Found"/>.</param>
/// <param name="Candidates">The date-shaped texts found, as written (for review).</param>
public sealed record FilenameDate(FilenameDateStatus Status, DateOnly? Date, IReadOnlyList<string> Candidates)
{
    /// <summary>Nothing found.</summary>
    public static readonly FilenameDate Nothing = new(FilenameDateStatus.None, null, []);
}

/// <summary>
/// Reads dates from file names (Phase 9.4.2). Deterministic and culture-independent: English month names, the Gregorian calendar, invariant digits. Accepted forms:
/// year-month-day with one separator (<c>-</c>, <c>.</c> or <c>_</c>), <c>Month D, YYYY</c>, <c>Mon. D, YYYY</c>, <c>Mon D YYYY</c>, <c>D Month YYYY</c>
/// and <c>D Mon YYYY</c>. Numeric day-month-year or month-day-year (<c>02.03.2001</c>, <c>16.11.2000</c>) is reported as ambiguous and never guessed, even when one
/// number exceeds 12, because a name may follow either convention. A lone year, resolutions (<c>1920x1080</c>, <c>1080p</c>), episode codes (<c>2x46</c>, <c>S01E05</c>)
/// audio layouts (<c>5.1</c>) and other numbers are not dates: every form needs a full year, a month and a day, digits must not run into the match, and a day written
/// before a month must stand alone (the <c>12</c> of <c>7x12 March 1999</c> is an episode number). Only the file name is read, never a directory.
/// </summary>
public static class FilenameDates
{
    private const int MinYear = 1900;
    private const int MaxYear = 2099;

    private static readonly string[] Months = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    // Month names and their common abbreviations (Sept as well as Sep). Longest first so "June" wins over "Jun".
    private static readonly string MonthPattern = string.Join('|', Months.Concat(["jan", "feb", "mar", "apr", "jun", "jul", "aug", "sept", "sep", "oct", "nov", "dec"]).OrderByDescending(m => m.Length));

    private static readonly Regex Iso = new(@"(?<![0-9])(?<y>(?:19|20)[0-9]{2})(?<s>[-._])(?<m>[0-9]{1,2})\k<s>(?<d>[0-9]{1,2})(?![0-9])", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    private static readonly Regex MonthFirst = new(@"(?<![a-z])(?<mn>" + MonthPattern + @")\.?[ _.-]?(?<d>[0-9]{1,2})(?:st|nd|rd|th)?,?[ _.-]+(?<y>(?:19|20)[0-9]{2})(?![0-9])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    // The day must stand alone (not the "12" of "7x12" or "E12") and touch the month through one separator, so "Show - 05 - May 2019" (an episode number before a
    // month and year) is not read as 5 May 2019.
    private static readonly Regex DayFirst = new(@"(?<![0-9a-z])(?<d>[0-9]{1,2})(?:st|nd|rd|th)?\.?[ _.-](?<mn>" + MonthPattern + @")\.?,?[ _.-]+(?<y>(?:19|20)[0-9]{2})(?![0-9])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    // Not after a letter either: "DD5.1.2020" is an audio layout and a year, not a date.
    private static readonly Regex Numeric = new(@"(?<![0-9A-Za-z])(?<a>[0-9]{1,2})(?<s>[-._/ ])(?<b>[0-9]{1,2})\k<s>(?<y>(?:19|20)[0-9]{2})(?![0-9])", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    /// <summary>Reads a file name (a path is reduced to its last part first; the extension is ignored).</summary>
    /// <param name="fileName">File name.</param>
    /// <returns>The suggestion.</returns>
    public static FilenameDate Parse(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) { return FilenameDate.Nothing; }
        var name = NameOnly(fileName);
        if (name.Length > 512) { name = name[..512]; }

        var found = new List<(int Start, int End, string Text, DateOnly? Date)>();
        var taken = new List<(int Start, int End)>();
        bool Free(Match m) => !taken.Any(t => m.Index < t.End && t.Start < m.Index + m.Length);
        void Take(Match m, DateOnly? date)
        {
            taken.Add((m.Index, m.Index + m.Length));
            found.Add((m.Index, m.Index + m.Length, m.Value.Trim(), date));
        }

        try
        {
            foreach (Match m in MonthFirst.Matches(name)) { if (Free(m)) { Take(m, Make(Int(m, "y"), MonthOf(m.Groups["mn"].Value), Int(m, "d"))); } }
            foreach (Match m in DayFirst.Matches(name)) { if (Free(m)) { Take(m, Make(Int(m, "y"), MonthOf(m.Groups["mn"].Value), Int(m, "d"))); } }
            foreach (Match m in Iso.Matches(name)) { if (Free(m)) { Take(m, Make(Int(m, "y"), Int(m, "m"), Int(m, "d"))); } }

            var ambiguous = new List<string>();
            foreach (Match m in Numeric.Matches(name))
            {
                if (!Free(m)) { continue; }
                taken.Add((m.Index, m.Index + m.Length));
                ambiguous.Add(m.Value.Trim());
            }

            var valid = found.Where(f => f.Date is not null).Select(f => f.Date!.Value).Distinct().ToList();
            var texts = found.Select(f => f.Text).Concat(ambiguous).ToList();
            if (valid.Count > 1) { return new FilenameDate(FilenameDateStatus.Conflict, null, texts); }
            if (valid.Count == 1 && ambiguous.Count > 0) { return new FilenameDate(FilenameDateStatus.Conflict, null, texts); }
            if (valid.Count == 1) { return new FilenameDate(FilenameDateStatus.Found, valid[0], texts); }
            if (ambiguous.Count > 0) { return new FilenameDate(FilenameDateStatus.Ambiguous, null, texts); }
            return found.Count > 0 ? new FilenameDate(FilenameDateStatus.Invalid, null, texts) : FilenameDate.Nothing;
        }
        catch (RegexMatchTimeoutException)
        {
            return FilenameDate.Nothing;
        }
    }

    /// <summary>The last part of a path (either separator), without its extension. Directories are never read.</summary>
    /// <param name="path">Path or name.</param>
    /// <returns>The bare name.</returns>
    public static string NameOnly(string path)
    {
        var cut = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
        var name = cut >= 0 ? path[(cut + 1)..] : path;
        var dot = name.LastIndexOf('.');
        return dot > 0 && name.Length - dot <= 6 && !name[(dot + 1)..].All(char.IsDigit) ? name[..dot] : name;
    }

    private static int Int(Match m, string group) => int.Parse(m.Groups[group].Value, NumberStyles.None, CultureInfo.InvariantCulture);

    private static int MonthOf(string text)
    {
        var t = text.ToLowerInvariant();
        for (var i = 0; i < Months.Length; i++)
        {
            if (Months[i].StartsWith(t, StringComparison.Ordinal) && t.Length >= 3) { return i + 1; }
        }

        return t == "sept" ? 9 : 0;
    }

    // A real Gregorian date in range, or null (2001-02-29, 2000-13-01, 1999-04-31).
    private static DateOnly? Make(int year, int month, int day)
        => year is >= MinYear and <= MaxYear && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;
}
