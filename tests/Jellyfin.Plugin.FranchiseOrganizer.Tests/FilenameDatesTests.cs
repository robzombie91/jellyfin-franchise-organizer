using System.Globalization;
using Jellyfin.Plugin.FranchiseOrganizer.Views;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.4.2: dates read from file names. Deterministic, culture-independent, never guessing.</summary>
public sealed class FilenameDatesTests
{
    [Theory]
    [InlineData("2000-11-16.mkv", "2000-11-16")]
    [InlineData("Show 2000.11.16 720p.mkv", "2000-11-16")]
    [InlineData("show_2000_11_16_x264.mkv", "2000-11-16")]
    [InlineData("Event - November 16, 2000.mkv", "2000-11-16")]
    [InlineData("Event - Nov. 16, 2000.mkv", "2000-11-16")]
    [InlineData("Event - Nov 16 2000.mkv", "2000-11-16")]
    [InlineData("Event - 16 November 2000.mkv", "2000-11-16")]
    [InlineData("Event - 16 Nov 2000.mkv", "2000-11-16")]
    [InlineData("SmackDown - 2x46 - Nov. 16, 2000.mkv", "2000-11-16")]
    [InlineData("Raw - 6x01 - January 5, 1998.mkv", "1998-01-05")]
    [InlineData("Raw - 6x01 - january 5, 1998.mkv", "1998-01-05")]
    [InlineData("Raw - 1998-01-05 - Raw is War 1998-01-05.mkv", "1998-01-05")]   // the same date twice is one date
    [InlineData("Show - Sept. 3, 2001.mkv", "2001-09-03")]
    [InlineData("Show - 3rd March 2001.mkv", "2001-03-03")]
    [InlineData("Show S01E05 1080p 2000-02-29.mkv", "2000-02-29")]                // leap year
    [InlineData("Show.2019.11.16.720p.x265.10bit.DDP5.1.mkv", "2019-11-16")]         // codec and audio numbers around a date
    [InlineData("Show - 12. May 2019.mkv", "2019-05-12")]
    [InlineData("Raw - 7x12 - 16 March 1999.mkv", "1999-03-16")]
    [InlineData("/media/tv/2019-01-01 Folder/Show - 2000-11-16.mkv", "2000-11-16")] // the directory is never read
    [InlineData(@"C:\tv\1999-01-01\Show - 2000-11-16.mkv", "2000-11-16")]
    public void ReadsUnambiguousDates(string name, string expected)
    {
        var r = FilenameDates.Parse(name);
        Assert.Equal(FilenameDateStatus.Found, r.Status);
        Assert.Equal(DateOnly.ParseExact(expected, "yyyy-MM-dd", CultureInfo.InvariantCulture), r.Date);
    }

    [Theory]
    [InlineData("Show S01E05 1080p.mkv")]
    [InlineData("Show 1920x1080 x264.mkv")]
    [InlineData("SmackDown - 2x46.mkv")]
    [InlineData("Movie (2000).mkv")]
    [InlineData("Movie 2000 1080p.mkv")]
    [InlineData("Show - 102 - 2000.mkv")]
    [InlineData("Show.S2000E11.mkv")]
    [InlineData("Show 2000x11x16.mkv")]
    [InlineData("Show 20001116.mkv")]          // compact digits are not read (too easily an ID or a CRC)
    [InlineData("Marvel 2 2005.mkv")]          // a month name must stand alone
    [InlineData("Raw - 7x12 March 1999.mkv")]  // an episode number before a month and year is not a day
    [InlineData("Show S01E05 May 2019.mkv")]
    [InlineData("Show - 05 - May 2019.mkv")]
    [InlineData("Show.DD5.1.2020.mkv")]        // an audio layout and a year
    [InlineData("Show 2160p HEVC HDR10 DTS-HD MA 7.1.mkv")]
    [InlineData("")]
    [InlineData(null)]
    public void FindsNothingInOtherNumbers(string? name)
    {
        var r = FilenameDates.Parse(name);
        Assert.Equal(FilenameDateStatus.None, r.Status);
        Assert.Null(r.Date);
    }

    [Theory]
    [InlineData("Show - 02.03.2001.mkv")]
    [InlineData("Show - 16.11.2000.mkv")]      // a day over 12 is still not guessed: the name may follow either convention
    [InlineData("Show - 11-16-2000.mkv")]
    [InlineData("Show - 5-6-1999.mkv")]
    public void NeverGuessesNumericDayMonthOrder(string name)
    {
        var r = FilenameDates.Parse(name);
        Assert.Equal(FilenameDateStatus.Ambiguous, r.Status);
        Assert.Null(r.Date);
        Assert.NotEmpty(r.Candidates);
    }

    [Theory]
    [InlineData("Show - 2001-02-29.mkv")]      // not a leap year
    [InlineData("Show - 1900-02-29.mkv")]      // century, not a leap year
    [InlineData("Show - 2000-13-01.mkv")]
    [InlineData("Show - 1999-04-31.mkv")]
    [InlineData("Show - February 30, 2004.mkv")]
    public void RejectsImpossibleCalendarDates(string name)
    {
        var r = FilenameDates.Parse(name);
        Assert.Equal(FilenameDateStatus.Invalid, r.Status);
        Assert.Null(r.Date);
    }

    [Theory]
    [InlineData("Show - 2000-11-16 - aired 2000-11-23.mkv")]
    [InlineData("Show - Nov 16, 2000 (2000-11-17).mkv")]
    [InlineData("Show - 2000-11-16 - 02.03.2001.mkv")]
    public void ReportsConflictsForReview(string name)
    {
        var r = FilenameDates.Parse(name);
        Assert.Equal(FilenameDateStatus.Conflict, r.Status);
        Assert.Null(r.Date);
        Assert.True(r.Candidates.Count >= 2);
    }

    [Fact]
    public void IsTheSameUnderEveryCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            var results = new[] { "tr-TR", "de-DE", "ar-SA", "th-TH", "ja-JP", "en-US" }.Select(c =>
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(c);
                return (FilenameDates.Parse("SmackDown - 2x46 - Nov. 16, 2000.mkv").Date, FilenameDates.Parse("RAW - DECEMBER 31, 1999.mkv").Date, FilenameDates.Parse("x 2004-02-29.mkv").Date);
            }).Distinct().ToList();
            Assert.Single(results);
            Assert.Equal((new DateOnly(2000, 11, 16), new DateOnly(1999, 12, 31), new DateOnly(2004, 2, 29)), results[0]);
        }
        finally
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = before;
        }
    }
}
