using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.FranchiseOrganizer.Services;

namespace Jellyfin.Plugin.FranchiseOrganizer.Model;

/// <summary>
/// A shareable franchise template (D-053, <c>docs/templates.md</c>): data only, with nothing specific to one server.
/// Titles are matched in each library by their provider IDs; entries point at titles through keys local to the file.
/// </summary>
public sealed record FranchiseTemplate
{
    /// <summary>The value of <see cref="Format"/>.</summary>
    public const string FormatName = "franchise-organizer-template";

    /// <summary>The template version this build reads and writes.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Gets the format marker.</summary>
    public required string Format { get; init; }

    /// <summary>Gets the template version.</summary>
    public required int TemplateVersion { get; init; }

    /// <summary>Gets the franchise name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets an optional description.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; init; }

    /// <summary>Gets the titles.</summary>
    public required IReadOnlyList<TemplateTitle> Titles { get; init; }

    /// <summary>Gets the viewing orders; the first is the default.</summary>
    public required IReadOnlyList<TemplateOrder> Orders { get; init; }
}

/// <summary>A series, movie or episode a template uses.</summary>
public sealed record TemplateTitle
{
    /// <summary>Gets the key entries use to refer to this title.</summary>
    public required string Key { get; init; }

    /// <summary>Gets the kind: series, movie or episode.</summary>
    public required string Kind { get; init; }

    /// <summary>Gets the title, for display only.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; init; }

    /// <summary>Gets the year, for display only.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Year { get; init; }

    /// <summary>Gets the provider IDs (Tmdb, Tvdb, Imdb).</summary>
    public required IReadOnlyDictionary<string, string> Ids { get; init; }
}

/// <summary>A viewing order of a template.</summary>
public sealed record TemplateOrder
{
    /// <summary>Gets the name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the presentation: grouped or flat.</summary>
    public required string Presentation { get; init; }

    /// <summary>Gets the ordering: manual (default) or chronological.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ordering { get; init; }

    /// <summary>Gets a value indicating whether the order is hidden from users.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; init; }

    /// <summary>Gets the entries.</summary>
    public required IReadOnlyList<TemplateEntry> Entries { get; init; }
}

/// <summary>One entry of an order: exactly one of <see cref="Series"/>, <see cref="Season"/>, <see cref="Item"/> or <see cref="Group"/> is set.</summary>
public sealed record TemplateEntry
{
    /// <summary>Gets the key of a whole series.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Series { get; init; }

    /// <summary>Gets the key of the series of a season entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Season { get; init; }

    /// <summary>Gets the season number of a season entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Number { get; init; }

    /// <summary>Gets the first episode of a season entry's range.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? First { get; init; }

    /// <summary>Gets the last episode of a season entry's range.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Last { get; init; }

    /// <summary>Gets the key of a film, special or episode.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Item { get; init; }

    /// <summary>Gets the category of an item entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; init; }

    /// <summary>Gets the anchor of an item entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TemplateAnchor? Anchor { get; init; }

    /// <summary>Gets the name of a group.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Group { get; init; }

    /// <summary>Gets the kind of a group.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; init; }

    /// <summary>Gets the item entries of a group.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TemplateEntry>? Items { get; init; }

    /// <summary>Gets the section name of a season or item entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>Gets section names of a series entry, by season number.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? SeasonNames { get; init; }

    /// <summary>Gets a value indicating whether the entry is hidden.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; init; }

    /// <summary>Gets the seasons of a series entry that are hidden.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? HiddenSeasons { get; init; }

    /// <summary>Gets the date correction of an item entry, YYYY-MM-DD.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Date { get; init; }

    /// <summary>Gets date corrections of a series or season entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TemplateEpisodeDate>? Dates { get; init; }

    /// <summary>Gets hidden episodes of a series or season entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TemplateEpisode>? HiddenEpisodes { get; init; }
}

/// <summary>Places an item between two episodes of a series.</summary>
public sealed record TemplateAnchor
{
    /// <summary>Gets the key of the series.</summary>
    public required string Series { get; init; }

    /// <summary>Gets the season number.</summary>
    public required int Season { get; init; }

    /// <summary>Gets the episode number.</summary>
    public required int Episode { get; init; }

    /// <summary>Gets after (default) or before.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placement { get; init; }
}

/// <summary>An episode by season and number.</summary>
public sealed record TemplateEpisode
{
    /// <summary>Gets the season number.</summary>
    public required int Season { get; init; }

    /// <summary>Gets the episode number.</summary>
    public required int Episode { get; init; }
}

/// <summary>A date correction for one episode.</summary>
public sealed record TemplateEpisodeDate
{
    /// <summary>Gets the season number.</summary>
    public required int Season { get; init; }

    /// <summary>Gets the episode number.</summary>
    public required int Episode { get; init; }

    /// <summary>Gets the date, YYYY-MM-DD.</summary>
    public required string Date { get; init; }
}

/// <summary>Reads and checks template files strictly (D-053): nothing unknown, duplicated or out of range is accepted.</summary>
public static partial class TemplateReader
{
    /// <summary>The largest template file accepted.</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>The most titles (the franchise source limit).</summary>
    public const int MaxTitles = FranchiseEditor.MaxSources;

    /// <summary>The longest description.</summary>
    public const int MaxDescription = 2000;

    /// <summary>The most date corrections and hidden episodes in one order.</summary>
    public const int MaxEpisodeDetails = 5000;

    /// <summary>Provider IDs a template may carry.</summary>
    public static readonly IReadOnlyList<string> Providers = ["Tmdb", "Tvdb", "Imdb"];

    /// <summary>Serialization of templates: strict on input, compact defaults left out on output.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly string[] Kinds = ["series", "movie", "episode"];
    private static readonly string[] Presentations = ["grouped", "flat"];
    private static readonly string[] Orderings = ["manual", "chronological"];
    private static readonly string[] Placements = ["after", "before"];
    private static readonly string[] Categories = ["movie", "special", "ova", "short", "featurette", "other"];
    private static readonly string[] GroupKinds = ["category", "arc", "era", "virtualSeason"];

    /// <summary>Reads a template, or throws an Invalid <see cref="FranchiseException"/> that says what is wrong.</summary>
    /// <param name="text">The file's text.</param>
    /// <returns>The checked template.</returns>
    public static FranchiseTemplate Parse(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
        {
            throw Invalid($"The template is larger than {MaxBytes / 1024 / 1024} MB.");
        }

        // The version is read first, so a newer file is refused as newer rather than as unreadable.
        try
        {
            using var raw = JsonDocument.Parse(text);
            if (raw.RootElement.ValueKind != JsonValueKind.Object || !raw.RootElement.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != FranchiseTemplate.FormatName)
            {
                throw Invalid("This is not a franchise template.");
            }

            if (raw.RootElement.TryGetProperty("templateVersion", out var version) && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var number) && number > FranchiseTemplate.CurrentVersion)
            {
                throw Invalid($"This template is version {number}, made for a newer version of the plugin. Update the plugin to use it.");
            }
        }
        catch (JsonException ex)
        {
            throw Invalid($"The template is not valid JSON: {Short(ex)}");
        }

        FranchiseTemplate? template;
        try
        {
            template = JsonSerializer.Deserialize<FranchiseTemplate>(text, Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw Invalid($"The template could not be read: {Short(ex)}");
        }

        if (template is null) { throw Invalid("The template is empty."); }
        if (Validate(template) is { } problem) { throw Invalid(problem); }
        return template;
    }

    /// <summary>Checks a template against every rule of the format.</summary>
    /// <param name="t">Template.</param>
    /// <returns>The first problem, or null.</returns>
    public static string? Validate(FranchiseTemplate t)
    {
        if (t.Format != FranchiseTemplate.FormatName) { return "This is not a franchise template."; }
        if (t.TemplateVersion != FranchiseTemplate.CurrentVersion) { return $"Template version {t.TemplateVersion} is not supported."; }
        if (Text(t.Name, DocumentValidator.MaxNameLength, false) is not null) { return $"name: 1 to {DocumentValidator.MaxNameLength} characters, no control characters."; }
        if (t.Description is not null && Text(t.Description, MaxDescription, true, allowEmpty: true) is not null) { return $"description: up to {MaxDescription} characters, no control characters."; }
        if (t.Titles is null || t.Titles.Count is 0 || t.Titles.Count > MaxTitles) { return $"titles: 1 to {MaxTitles} are needed."; }
        if (t.Orders is null || t.Orders.Count is 0 || t.Orders.Count > DocumentValidator.MaxViews) { return $"orders: 1 to {DocumentValidator.MaxViews} are needed."; }

        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < t.Titles.Count; i++)
        {
            var title = t.Titles[i];
            var at = $"titles[{i}]";
            if (title is null) { return $"{at}: empty."; }
            if (title.Key is null || !KeyPattern().IsMatch(title.Key)) { return $"{at}.key: 1 to 40 letters, digits, '-' or '_'."; }
            if (kinds.ContainsKey(title.Key)) { return $"{at}.key: \"{title.Key}\" is used twice."; }
            if (!Kinds.Contains(title.Kind, StringComparer.Ordinal)) { return $"{at}.kind: series, movie or episode."; }
            if (title.Title is not null && Text(title.Title, DocumentValidator.MaxNameLength, false) is not null) { return $"{at}.title: 1 to {DocumentValidator.MaxNameLength} characters, no control characters."; }
            if (title.Year is < 1800 or > 2200) { return $"{at}.year: between 1800 and 2200."; }
            if (title.Ids is null) { return $"{at}.ids: required (it may be empty)."; }
            foreach (var (provider, value) in title.Ids)
            {
                if (!Providers.Contains(provider, StringComparer.Ordinal)) { return $"{at}.ids: \"{Clip(provider)}\" is not a supported provider (Tmdb, Tvdb, Imdb)."; }
                if (!ValidId(provider, value)) { return $"{at}.ids.{provider}: \"{Clip(value)}\" is not a valid {provider} ID."; }
            }

            kinds[title.Key] = title.Kind;
        }

        for (var o = 0; o < t.Orders.Count; o++)
        {
            var order = t.Orders[o];
            var at = $"orders[{o}]";
            if (order is null) { return $"{at}: empty."; }
            if (Text(order.Name, DocumentValidator.MaxNameLength, false) is not null) { return $"{at}.name: 1 to {DocumentValidator.MaxNameLength} characters."; }
            if (!Presentations.Contains(order.Presentation, StringComparer.Ordinal)) { return $"{at}.presentation: grouped or flat."; }
            if (order.Ordering is not null && !Orderings.Contains(order.Ordering, StringComparer.Ordinal)) { return $"{at}.ordering: manual or chronological."; }
            if (order.Hidden && o == 0) { return $"{at}.hidden: the first order is the default and cannot be hidden."; }
            if (order.Entries is null) { return $"{at}.entries: required."; }

            var count = 0;
            var details = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var e = 0; e < order.Entries.Count; e++)
            {
                var entry = order.Entries[e];
                var where = $"{at}.entries[{e}]";
                if (entry is null) { return $"{where}: empty."; }
                count++;
                if (entry.Group is not null)
                {
                    if (entry.Series is not null || entry.Season is not null || entry.Item is not null || entry.Number is not null || entry.First is not null || entry.Last is not null || entry.Category is not null || entry.Anchor is not null
                        || entry.Name is not null || entry.SeasonNames is not null || entry.Dates is not null || entry.HiddenEpisodes is not null || entry.HiddenSeasons is not null || entry.Date is not null)
                    {
                        return $"{where}: a group entry has only group, kind, items and hidden.";
                    }

                    if (Text(entry.Group, DocumentValidator.MaxNameLength, false) is not null) { return $"{where}.group: a name of 1 to {DocumentValidator.MaxNameLength} characters."; }
                    if (!GroupKinds.Contains(entry.Kind, StringComparer.Ordinal)) { return $"{where}.kind: category, arc, era or virtualSeason."; }
                    if (entry.Items is null) { return $"{where}.items: required (it may be empty)."; }
                    for (var c = 0; c < entry.Items.Count; c++)
                    {
                        count++;
                        var child = entry.Items[c];
                        if (child?.Item is null) { return $"{where}.items[{c}]: a group holds item entries only."; }
                        if (CheckItem(child, $"{where}.items[{c}]", kinds, seen) is { } p) { return p; }
                    }

                    continue;
                }

                if (entry.Kind is not null || entry.Items is not null) { return $"{where}: kind and items belong to group entries."; }
                var shapes = (entry.Series is null ? 0 : 1) + (entry.Season is null ? 0 : 1) + (entry.Item is null ? 0 : 1);
                if (shapes != 1) { return $"{where}: exactly one of series, season, item or group is needed."; }
                if (entry.Item is not null)
                {
                    if (CheckItem(entry, where, kinds, seen) is { } p) { return p; }
                    continue;
                }

                var key = entry.Series ?? entry.Season!;
                if (!kinds.TryGetValue(key, out var kind)) { return $"{where}: no title has the key \"{Clip(key)}\"."; }
                if (kind != "series") { return $"{where}: \"{key}\" is a {kind}, not a series."; }
                if (entry.Category is not null || entry.Anchor is not null || entry.Date is not null) { return $"{where}: category, anchor and date belong to item entries."; }
                int? only = null;
                if (entry.Series is not null)
                {
                    if (entry.Number is not null || entry.First is not null || entry.Last is not null) { return $"{where}: number, first and last belong to season entries."; }
                    if (entry.Name is not null) { return $"{where}.name: a series entry names its seasons with seasonNames."; }
                    if (!seen.Add("series:" + key)) { return $"{where}: the series \"{key}\" is already in this order."; }
                    foreach (var (season, name) in entry.SeasonNames ?? new Dictionary<string, string>())
                    {
                        if (!int.TryParse(season, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) || number is < DocumentValidator.MinSeasonKey or > DocumentValidator.MaxSeasonNumber) { return $"{where}.seasonNames: \"{Clip(season)}\" is not a season number."; }
                        if (Text(name, DocumentValidator.MaxNameLength, false) is not null) { return $"{where}.seasonNames.{season}: 1 to {DocumentValidator.MaxNameLength} characters."; }
                    }

                    var hiddenSeasons = new HashSet<int>();
                    foreach (var season in entry.HiddenSeasons ?? [])
                    {
                        if (season is < DocumentValidator.MinSeasonKey or > DocumentValidator.MaxSeasonNumber || !hiddenSeasons.Add(season)) { return $"{where}.hiddenSeasons: {season} is not a season number, or is listed twice."; }
                    }
                }
                else
                {
                    if (entry.SeasonNames is not null || entry.HiddenSeasons is not null) { return $"{where}: seasonNames and hiddenSeasons belong to series entries; a season entry uses name and hidden."; }
                    if (entry.Number is not { } number || number is < DocumentValidator.MinSeasonKey or > DocumentValidator.MaxSeasonNumber) { return $"{where}.number: a season number is required."; }
                    if (!DocumentValidator.ValidRange(entry.First, entry.Last)) { return $"{where}: first and last need numbers from 0 to {DocumentValidator.MaxEpisodeNumber}, and first cannot come after last."; }
                    if (entry.Name is not null && Text(entry.Name, DocumentValidator.MaxNameLength, false) is not null) { return $"{where}.name: 1 to {DocumentValidator.MaxNameLength} characters."; }
                    if (!seen.Add($"season:{key}:{number}:{entry.First}:{entry.Last}")) { return $"{where}: this season with the same range is already in this order."; }
                    only = number;
                }

                var episodes = new HashSet<(int, int)>();
                foreach (var date in entry.Dates ?? [])
                {
                    if (date is null || !ValidEpisode(date.Season, date.Episode)) { return $"{where}.dates: a season and episode number are required."; }
                    if (only is { } s && date.Season != s) { return $"{where}.dates: season {date.Season} is not season {s}."; }
                    if (!TryDate(date.Date, out _)) { return $"{where}.dates: \"{Clip(date.Date)}\" is not a date (YYYY-MM-DD, 1900 to 2200)."; }
                    if (!episodes.Add((date.Season, date.Episode))) { return $"{where}.dates: S{date.Season}E{date.Episode} is listed twice."; }
                    details++;
                }

                var hidden = new HashSet<(int, int)>();
                foreach (var episode in entry.HiddenEpisodes ?? [])
                {
                    if (episode is null || !ValidEpisode(episode.Season, episode.Episode)) { return $"{where}.hiddenEpisodes: a season and episode number are required."; }
                    if (only is { } s && episode.Season != s) { return $"{where}.hiddenEpisodes: season {episode.Season} is not season {s}."; }
                    if (!hidden.Add((episode.Season, episode.Episode))) { return $"{where}.hiddenEpisodes: S{episode.Season}E{episode.Episode} is listed twice."; }
                    details++;
                }
            }

            if (count > DocumentValidator.MaxNodes) { return $"{at}: at most {DocumentValidator.MaxNodes} entries."; }
            if (details > MaxEpisodeDetails) { return $"{at}: at most {MaxEpisodeDetails} date corrections and hidden episodes."; }
        }

        return null;
    }

    /// <summary>Whether a value is a valid ID of a provider.</summary>
    /// <param name="provider">Tmdb, Tvdb or Imdb.</param>
    /// <param name="value">Value.</param>
    /// <returns>True if valid.</returns>
    public static bool ValidId(string provider, string? value) => value is not null && provider switch
    {
        "Tmdb" or "Tvdb" => DigitsPattern().IsMatch(value),
        "Imdb" => ImdbPattern().IsMatch(value),
        _ => false
    };

    /// <summary>Reads a YYYY-MM-DD date between 1900 and 2200.</summary>
    /// <param name="text">Text.</param>
    /// <param name="date">The date, UTC midnight.</param>
    /// <returns>True if valid.</returns>
    public static bool TryDate(string? text, out DateTime date)
    {
        date = default;
        if (text is null || !DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)) { return false; }
        if (parsed.Year is < 1900 or > 2200) { return false; }
        date = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        return true;
    }

    /// <summary>Serializes a template.</summary>
    /// <param name="template">Template.</param>
    /// <returns>JSON.</returns>
    public static string Write(FranchiseTemplate template) => JsonSerializer.Serialize(template, Json);

    private static string? CheckItem(TemplateEntry entry, string where, Dictionary<string, string> kinds, HashSet<string> seen)
    {
        if (entry.Series is not null || entry.Season is not null || entry.Group is not null || entry.Kind is not null || entry.Items is not null) { return $"{where}: exactly one of series, season, item or group is needed."; }
        if (entry.Number is not null || entry.First is not null || entry.Last is not null || entry.SeasonNames is not null || entry.Dates is not null || entry.HiddenEpisodes is not null || entry.HiddenSeasons is not null) { return $"{where}: an item entry has only item, category, anchor, date, name and hidden."; }
        if (entry.Date is not null && !TryDate(entry.Date, out _)) { return $"{where}.date: \"{Clip(entry.Date)}\" is not a date (YYYY-MM-DD, 1900 to 2200)."; }
        if (!kinds.TryGetValue(entry.Item!, out var kind)) { return $"{where}: no title has the key \"{Clip(entry.Item!)}\"."; }
        if (kind == "series") { return $"{where}: \"{entry.Item}\" is a series; use a series or season entry."; }
        if (entry.Category is not null && !Categories.Contains(entry.Category, StringComparer.Ordinal)) { return $"{where}.category: movie, special, ova, short, featurette or other."; }
        if (entry.Name is not null && Text(entry.Name, DocumentValidator.MaxNameLength, false) is not null) { return $"{where}.name: 1 to {DocumentValidator.MaxNameLength} characters."; }
        if (entry.Anchor is { } a)
        {
            if (a.Series is null || !kinds.TryGetValue(a.Series, out var anchorKind)) { return $"{where}.anchor: no title has the key \"{Clip(a.Series ?? string.Empty)}\"."; }
            if (anchorKind != "series") { return $"{where}.anchor: \"{a.Series}\" is not a series."; }
            if (!ValidEpisode(a.Season, a.Episode)) { return $"{where}.anchor: a season and episode number are required."; }
            if (a.Placement is not null && !Placements.Contains(a.Placement, StringComparer.Ordinal)) { return $"{where}.anchor.placement: after or before."; }
        }

        return seen.Add("item:" + entry.Item) ? null : $"{where}: \"{entry.Item}\" is already in this order.";
    }

    private static bool ValidEpisode(int season, int episode)
        => season is >= DocumentValidator.MinSeasonKey and <= DocumentValidator.MaxSeasonNumber && episode is >= 0 and <= DocumentValidator.MaxEpisodeNumber;

    private static string? Text(string? value, int max, bool multiline, bool allowEmpty = false)
    {
        if (value is null || (!allowEmpty && string.IsNullOrWhiteSpace(value)) || value.Length > max) { return "length"; }
        foreach (var c in value)
        {
            if (char.IsControl(c) && !(multiline && c is '\n' or '\r' or '\t')) { return "control"; }
        }

        return null;
    }

    private static string Clip(string value) => value.Length <= 40 ? value : value[..40] + "…";

    private static string Short(Exception ex) => ex.Message.Length <= 300 ? ex.Message : ex.Message[..300];

    private static FranchiseException Invalid(string message) => new(FranchiseError.Invalid, message);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[0-9]{1,12}$")]
    private static partial Regex DigitsPattern();

    [GeneratedRegex("^tt[0-9]{5,12}$")]
    private static partial Regex ImdbPattern();
}
