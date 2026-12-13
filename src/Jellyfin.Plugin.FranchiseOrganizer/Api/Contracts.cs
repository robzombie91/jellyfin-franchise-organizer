using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Resolution;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using MediaBrowser.Model.Dto;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>A page of results.</summary>
/// <typeparam name="T">Element type.</typeparam>
/// <param name="Items">Page.</param>
/// <param name="TotalRecordCount">Total.</param>
/// <param name="StartIndex">Offset.</param>
/// <param name="Revision">What the pages of a browse are built from (document and library index). Send it back as <c>ifRevision</c> with the next page; a change answers 412 (D-034).</param>
public record Page<T>(IReadOnlyList<T> Items, int TotalRecordCount, int StartIndex, string? Revision = null);

/// <summary>A franchise as seen by a user.</summary>
/// <param name="Id">ID.</param>
/// <param name="Name">Name.</param>
/// <param name="CollectionId">BoxSet, if visible to the user.</param>
/// <param name="HiddenModes">Viewing modes the administrator hid on the franchise page (a presentation choice, not access control).</param>
/// <param name="DefaultMode">The administrator's default viewing mode, or null.</param>
/// <param name="InlineViewer">Where the inline episode viewer appears: all, seasons or disabled.</param>
public record FranchiseSummary(Guid Id, string Name, Guid? CollectionId, IReadOnlyList<string>? HiddenModes = null, string? DefaultMode = null, string InlineViewer = "all");

/// <summary>A visible source and its native item.</summary>
/// <param name="SourceId">Source ID.</param>
/// <param name="Item">Jellyfin item with the user's data.</param>
public record SourceItem(Guid SourceId, BaseItemDto Item);

/// <summary>Create request.</summary>
/// <param name="Name">Name.</param>
/// <param name="SeriesIds">Series item IDs, in order.</param>
public record CreateFranchiseRequest(string? Name, IReadOnlyList<Guid>? SeriesIds);

/// <summary>Replace request.</summary>
/// <param name="Name">Name.</param>
/// <param name="Sources">Complete member list.</param>
public record UpdateFranchiseRequest(string? Name, IReadOnlyList<SourceInput?>? Sources);

/// <summary>Administrator list entry.</summary>
/// <param name="Id">ID.</param>
/// <param name="Name">Name.</param>
/// <param name="ETag">Current entity tag.</param>
/// <param name="UnresolvedSources">Sources that are missing or ambiguous.</param>
public record AdminSummary(Guid Id, string Name, string ETag, int UnresolvedSources);

/// <summary>A possible target of an ambiguous reference.</summary>
/// <param name="ItemId">Item ID.</param>
/// <param name="Name">Name.</param>
/// <param name="Path">Path.</param>
/// <param name="ProviderIds">Provider IDs.</param>
public record CandidateInfo(Guid ItemId, string Name, string? Path, IReadOnlyDictionary<string, string> ProviderIds);

/// <summary>A source with its resolution.</summary>
/// <param name="SourceId">Source ID.</param>
/// <param name="Status">Resolution.</param>
/// <param name="ItemId">Resolved item.</param>
/// <param name="Reference">Stored reference; omitted when it resolves to an item the caller cannot see.</param>
/// <param name="Candidates">Visible candidates when ambiguous or awaiting approval.</param>
public record AdminSource(Guid SourceId, ResolutionStatus Status, Guid? ItemId, MediaRef? Reference, IReadOnlyList<CandidateInfo> Candidates);

/// <summary>Administrator view of a franchise.</summary>
/// <param name="Id">ID.</param>
/// <param name="Name">Name.</param>
/// <param name="Revision">Revision.</param>
/// <param name="ETag">Entity tag to send as If-Match.</param>
/// <param name="CollectionId">BoxSet.</param>
/// <param name="Sources">Sources.</param>
/// <param name="Views">Views.</param>
public record AdminFranchise(Guid Id, string Name, long Revision, string ETag, Guid? CollectionId, IReadOnlyList<AdminSource> Sources, IReadOnlyList<FranchiseView> Views);

/// <summary>Result of a write.</summary>
/// <param name="Franchise">Franchise after the write.</param>
/// <param name="Projection">Collection result.</param>
public record WriteResult(AdminFranchise Franchise, ProjectionResult Projection);

/// <summary>Whether a franchise replaces its originals in library listings.</summary>
/// <param name="Enabled">On or off.</param>
public record HidingSetting(bool Enabled);

/// <summary>Presentation of a franchise in Jellyfin Web: its library card and the hiding of its originals.</summary>
/// <param name="ShowInLibrary">Whether a card appears in the libraries holding its members.</param>
/// <param name="HideOriginals">Whether the members' own cards are replaced by that card.</param>
/// <param name="Description">The franchise's own description (null leaves it as it is when writing, empty clears it).</param>
/// <param name="DisplayLibraryIds">Libraries whose listings show the card (stable library IDs). Empty = automatic placement (every library holding a member). Null leaves it as it is when writing.</param>
/// <param name="Warning">Read-only: set when a chosen library no longer exists.</param>
/// <param name="SortName">The name the card sorts by in a library sorted by name (null leaves it as it is when writing, empty clears it; at most 200 characters, no control characters).</param>
/// <param name="PosterItemId">A series or movie member whose primary image is the poster. Stored as the member's stable source reference and resolved when read, so it follows a renamed file; reading returns null if the source is no longer available.</param>
/// <param name="BackdropItemId">A series or movie member whose first backdrop is the backdrop (same rules).</param>
/// <param name="ArtworkChosen">Write: true to apply <paramref name="PosterItemId"/> and <paramref name="BackdropItemId"/> as given (null = automatic); false or omitted leaves the artwork as it is.</param>
/// <param name="HiddenModes">Viewing modes hidden from users (flat, grouped, manual, chronological); empty = all shown. Writing: null leaves it as it is; at least one mode must stay enabled.</param>
/// <param name="DefaultMode">The mode shown when a user has no valid remembered one (null/empty = automatic; it cannot be a hidden mode). Writing: null leaves it as it is, empty clears it.</param>
/// <param name="Version">Read: a token for these settings, also sent as the ETag header. Write it back as If-Match; a stale value is refused with 412 and nothing is changed.</param>
/// <param name="SettingsProblem">Read-only: set when settings.json cannot be read (with how to recover); writes are refused while it is set.</param>
/// <param name="PosterMode">Poster source: <c>auto</c>, <c>member</c> (see <paramref name="PosterItemId"/>) or <c>custom</c> (an uploaded image). Reading always returns it. Writing: null leaves the poster as it is; <c>custom</c> without <paramref name="PosterUpload"/> keeps the image already stored.</param>
/// <param name="BackdropMode">The same for the backdrop.</param>
/// <param name="PosterUpload">Write: token returned by the staging upload, to make that image the poster when saved. Unused tokens expire after an hour and change nothing.</param>
/// <param name="BackdropUpload">Write: the same for the backdrop.</param>
/// <param name="PosterCustom">Read: the uploaded poster, if any.</param>
/// <param name="BackdropCustom">Read: the uploaded backdrop, if any.</param>
/// <param name="InlineViewer">Where the inline episode viewer appears: <c>all</c> (every mode), <c>seasons</c> (season groups only) or <c>disabled</c>. Reading always returns it. Writing: null leaves it as it is.</param>
public record PresentationSetting(bool ShowInLibrary, bool HideOriginals, string? Description = null, IReadOnlyList<Guid>? DisplayLibraryIds = null, string? Warning = null, string? SortName = null, Guid? PosterItemId = null, Guid? BackdropItemId = null, bool ArtworkChosen = false, string? Version = null, string? SettingsProblem = null, string? PosterMode = null, string? BackdropMode = null, string? PosterUpload = null, string? BackdropUpload = null, CustomArtworkInfo? PosterCustom = null, CustomArtworkInfo? BackdropCustom = null, IReadOnlyList<string>? HiddenModes = null, string? DefaultMode = null, string? InlineViewer = null);

/// <summary>An uploaded image of a franchise.</summary>
/// <param name="Version">Changes with the content (image URLs carry it as <c>v</c>).</param>
/// <param name="Width">Pixels.</param>
/// <param name="Height">Pixels.</param>
/// <param name="Bytes">Size.</param>
/// <param name="ContentType">image/jpeg, image/png or image/webp.</param>
/// <param name="Available">False if the stored file is missing or unreadable (the franchise then uses automatic artwork).</param>
public record CustomArtworkInfo(string Version, int Width, int Height, long Bytes, string ContentType, bool Available);

/// <summary>A staged (not yet saved) upload.</summary>
/// <param name="Token">Send as PosterUpload or BackdropUpload when saving.</param>
/// <param name="ContentType">Detected type.</param>
/// <param name="Width">Pixels.</param>
/// <param name="Height">Pixels.</param>
/// <param name="Bytes">Size.</param>
public record ArtworkUploadResult(string Token, string ContentType, int Width, int Height, long Bytes);

/// <summary>The state of the settings file.</summary>
/// <param name="Problem">Why it cannot be used and how to recover, or null when it is fine.</param>
public record SettingsStatus(string? Problem);

/// <summary>Everything the administrator navigation needs about one franchise, in one request.</summary>
/// <param name="Id">ID.</param>
/// <param name="Name">Name.</param>
/// <param name="ETag">Current entity tag.</param>
/// <param name="CollectionId">BoxSet.</param>
/// <param name="Sources">Number of sources.</param>
/// <param name="Series">Series sources.</param>
/// <param name="Movies">Movie sources.</param>
/// <param name="Episodes">Episode sources.</param>
/// <param name="Views">Number of viewing orders.</param>
/// <param name="Unresolved">Sources that are missing, ambiguous or awaiting approval.</param>
/// <param name="Missing">Sources with no candidate at all.</param>
/// <param name="Status"><c>ok</c>, <c>warn</c> (a source needs attention) or <c>bad</c> (a source is missing).</param>
/// <param name="ImageItemId">Item whose primary image is the thumbnail: the chosen poster, else the collection, else the first resolved member with an image.</param>
/// <param name="ShowInLibrary">Whether the card is shown.</param>
/// <param name="HideOriginals">Whether the originals are hidden.</param>
/// <param name="DisplayLibraryIds">Chosen display libraries (empty = automatic).</param>
/// <param name="SortName">Custom sort name, if any.</param>
/// <param name="CustomPoster">Version of the uploaded poster when one is in use (the thumbnail is then that image, from the artwork route), else null.</param>
public record FranchiseNavSummary(Guid Id, string Name, string ETag, Guid? CollectionId, int Sources, int Series, int Movies, int Episodes, int Views, int Unresolved, int Missing, string Status, Guid? ImageItemId, bool ShowInLibrary, bool HideOriginals, IReadOnlyList<Guid> DisplayLibraryIds, string? SortName, string? CustomPoster = null);
