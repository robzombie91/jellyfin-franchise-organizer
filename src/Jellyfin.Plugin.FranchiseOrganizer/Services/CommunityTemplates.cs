using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.FranchiseOrganizer.Model;

namespace Jellyfin.Plugin.FranchiseOrganizer.Services;

/// <summary>A community review of a template, as published in the index.</summary>
/// <param name="Author">GitHub login.</param>
/// <param name="Rating">1 to 5, if the review gave one.</param>
/// <param name="Text">Text (plain, shortened).</param>
/// <param name="Date">When.</param>
public record CommunityReview(string Author, int? Rating, string Text, DateTimeOffset? Date);

/// <summary>A published community template.</summary>
/// <param name="Slug">File name, without .json.</param>
/// <param name="Name">Franchise name.</param>
/// <param name="Description">Description.</param>
/// <param name="Titles">Number of titles.</param>
/// <param name="Orders">Number of viewing orders.</param>
/// <param name="Sha256">SHA-256 of the file.</param>
/// <param name="Issue">The submission issue, where votes and reviews are made.</param>
/// <param name="VotesUp">👍 on the submission.</param>
/// <param name="VotesDown">👎 on the submission.</param>
/// <param name="Rating">Average rating, 1 to 5.</param>
/// <param name="Ratings">Number of ratings.</param>
/// <param name="Reviews">Number of reviews.</param>
/// <param name="LatestReviews">The latest reviews.</param>
/// <param name="Submitter">GitHub login of the submitter.</param>
/// <param name="ApprovedAt">When a maintainer approved it.</param>
public record CommunityTemplate(string Slug, string Name, string? Description, int Titles, int Orders, string Sha256, int Issue, int VotesUp, int VotesDown,
    double? Rating, int Ratings, int Reviews, IReadOnlyList<CommunityReview>? LatestReviews, string? Submitter, DateTimeOffset? ApprovedAt);

/// <summary>The published index of community templates.</summary>
/// <param name="Format">franchise-organizer-template-index.</param>
/// <param name="IndexVersion">1.</param>
/// <param name="GeneratedAt">When the index was built.</param>
/// <param name="Templates">Templates.</param>
public record CommunityIndex(string Format, int IndexVersion, DateTimeOffset GeneratedAt, IReadOnlyList<CommunityTemplate> Templates);

/// <summary>A community template as the admin page shows it, with links built by the server.</summary>
/// <param name="Template">Template.</param>
/// <param name="ReviewUrl">Where to vote and review (the submission issue).</param>
public record CommunityEntry(CommunityTemplate Template, string ReviewUrl);

/// <summary>The community templates the admin page lists.</summary>
/// <param name="Templates">Templates, most liked first.</param>
/// <param name="GeneratedAt">When the index was built.</param>
/// <param name="SubmitUrl">The submission form.</param>
/// <param name="Source">Where the templates come from.</param>
public record CommunityListing(IReadOnlyList<CommunityEntry> Templates, DateTimeOffset GeneratedAt, string SubmitUrl, string Source);

/// <summary>
/// Reads the community template collection: approved templates on the repository's <c>templates</c> branch, with an index the
/// repository's workflow rebuilds (votes, ratings, reviews). Read-only GET requests to one fixed host; nothing about the library
/// or its users is sent. Every answer is size-limited and validated; a template must match the SHA-256 the index lists.
/// </summary>
public sealed partial class CommunityTemplates
{
    /// <summary>The repository.</summary>
    public const string Repository = "robzombie91/jellyfin-franchise-organizer";

    /// <summary>The branch that holds approved templates.</summary>
    public const string Branch = "templates";

    /// <summary>The largest index accepted.</summary>
    public const int MaxIndexBytes = 1024 * 1024;

    /// <summary>The most templates listed.</summary>
    public const int MaxTemplates = 2000;

    /// <summary>The issue form for submissions.</summary>
    public const string SubmitUrl = "https://github.com/" + Repository + "/issues/new?template=template-submission.yml";

    private const string Raw = "https://raw.githubusercontent.com/" + Repository + "/" + Branch + "/";
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false };

    private readonly IHttpClientFactory _http;
    private readonly Func<DateTimeOffset> _now;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (CommunityIndex Index, DateTimeOffset At)? _cached;

    /// <summary>Initializes a new instance of the <see cref="CommunityTemplates"/> class.</summary>
    /// <param name="http">HTTP clients.</param>
    /// <param name="now">Clock (tests).</param>
    public CommunityTemplates(IHttpClientFactory http, Func<DateTimeOffset>? now = null)
    {
        _http = http;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Lists the approved templates, most liked first. Cached for 10 minutes unless <paramref name="refresh"/>.</summary>
    /// <param name="refresh">Ignore the cache.</param>
    /// <param name="cancel">Cancellation.</param>
    /// <returns>The listing.</returns>
    public async Task<CommunityListing> ListAsync(bool refresh, CancellationToken cancel)
    {
        var index = await IndexAsync(refresh, cancel).ConfigureAwait(false);
        var listed = index.Templates
            .OrderByDescending(t => t.VotesUp - t.VotesDown).ThenByDescending(t => t.Rating ?? 0).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(t => new CommunityEntry(t, ReviewUrl(t.Issue)))
            .ToList();
        return new CommunityListing(listed, index.GeneratedAt, SubmitUrl, $"https://github.com/{Repository}/tree/{Branch}");
    }

    /// <summary>Downloads one approved template and checks it against the index and the format.</summary>
    /// <param name="slug">Its slug.</param>
    /// <param name="cancel">Cancellation.</param>
    /// <returns>The template's text.</returns>
    public async Task<string> GetAsync(string slug, CancellationToken cancel)
    {
        if (slug is null || !SlugPattern().IsMatch(slug)) { throw new FranchiseException(FranchiseError.NotFound, "No such community template."); }
        var index = await IndexAsync(false, cancel).ConfigureAwait(false);
        var entry = index.Templates.FirstOrDefault(t => t.Slug == slug) ?? throw new FranchiseException(FranchiseError.NotFound, "No such community template.");
        var bytes = await FetchAsync($"templates/{slug}.json", TemplateReader.MaxBytes, cancel).ConfigureAwait(false);
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), entry.Sha256, StringComparison.Ordinal))
        {
            // The index and the file disagree (an update in progress, or tampering): use neither.
            _cached = null;
            throw new FranchiseException(FranchiseError.Conflict, "The downloaded template does not match the community index. Try again in a few minutes.");
        }

        var text = Encoding.UTF8.GetString(bytes);
        TemplateReader.Parse(text); // the same strict checks as an uploaded file
        return text;
    }

    /// <summary>The page where a template is voted on and reviewed.</summary>
    /// <param name="issue">Submission issue.</param>
    /// <returns>URL.</returns>
    public static string ReviewUrl(int issue) => string.Create(CultureInfo.InvariantCulture, $"https://github.com/{Repository}/issues/{issue}");

    /// <summary>Checks an index, or says what is wrong with it.</summary>
    /// <param name="index">Index.</param>
    /// <returns>The first problem, or null.</returns>
    public static string? Validate(CommunityIndex? index)
    {
        if (index is null || index.Format != "franchise-organizer-template-index" || index.IndexVersion != 1 || index.Templates is null) { return "not a version 1 template index"; }
        if (index.Templates.Count > MaxTemplates) { return "too many templates"; }
        var slugs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in index.Templates)
        {
            if (t is null || t.Slug is null || !SlugPattern().IsMatch(t.Slug) || !slugs.Add(t.Slug)) { return "invalid or repeated slug"; }
            if (!DocumentValidator.ValidName(t.Name) || t.Name.Any(char.IsControl)) { return $"{t.Slug}: invalid name"; }
            if (t.Description is { Length: > TemplateReader.MaxDescription }) { return $"{t.Slug}: description too long"; }
            if (t.Sha256 is null || !ShaPattern().IsMatch(t.Sha256)) { return $"{t.Slug}: invalid sha256"; }
            if (t.Issue < 1 || t.Titles is < 1 or > TemplateReader.MaxTitles || t.Orders is < 1 or > DocumentValidator.MaxViews || t.VotesUp < 0 || t.VotesDown < 0 || t.Ratings < 0 || t.Reviews < 0) { return $"{t.Slug}: invalid counts"; }
            if (t.Rating is { } r && (double.IsNaN(r) || r < 1 || r > 5)) { return $"{t.Slug}: invalid rating"; }
            if (t.Submitter is { } s && !LoginPattern().IsMatch(s)) { return $"{t.Slug}: invalid submitter"; }
            if (t.LatestReviews is { Count: > 5 }) { return $"{t.Slug}: too many reviews"; }
            foreach (var review in t.LatestReviews ?? [])
            {
                if (review is null || review.Author is null || !LoginPattern().IsMatch(review.Author) || review.Text is null || review.Text.Length > 600 || review.Rating is < 1 or > 5) { return $"{t.Slug}: invalid review"; }
            }
        }

        return null;
    }

    private async Task<CommunityIndex> IndexAsync(bool refresh, CancellationToken cancel)
    {
        await _gate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (!refresh && _cached is { } c && _now() - c.At < Fresh) { return c.Index; }
            var bytes = await FetchAsync("index.json", MaxIndexBytes, cancel).ConfigureAwait(false);
            CommunityIndex? index;
            try { index = JsonSerializer.Deserialize<CommunityIndex>(bytes, Json); }
            catch (JsonException) { index = null; }
            if (Validate(index) is { } problem) { throw new FranchiseException(FranchiseError.Unavailable, $"The community template index could not be read ({problem})."); }
            _cached = (index!, _now());
            return index!;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<byte[]> FetchAsync(string path, int max, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var client = _http.CreateClient("FranchiseOrganizer.Community");
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Raw + path));
            request.Headers.UserAgent.ParseAdd("Jellyfin-FranchiseOrganizer");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { throw new FranchiseException(FranchiseError.Unavailable, "The community template collection is not published yet."); }
            if (!response.IsSuccessStatusCode) { throw new FranchiseException(FranchiseError.Unavailable, $"GitHub answered {(int)response.StatusCode}. Try again later."); }
            if (response.Content.Headers.ContentLength is > 0 and var length && length > max) { throw new FranchiseException(FranchiseError.Unavailable, "The community file is too large."); }
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > max) { throw new FranchiseException(FranchiseError.Unavailable, "The community file is too large."); }
                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            throw new FranchiseException(FranchiseError.Unavailable, "GitHub could not be reached. Check the server's internet connection and try again.");
        }
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,99}$")]
    private static partial Regex SlugPattern();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex ShaPattern();

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})(\\[bot\\])?$")]
    private static partial Regex LoginPattern();
}
