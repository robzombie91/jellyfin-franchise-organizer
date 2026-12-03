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
public record FranchiseSummary(Guid Id, string Name, Guid? CollectionId);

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
public record PresentationSetting(bool ShowInLibrary, bool HideOriginals, string? Description = null, IReadOnlyList<Guid>? DisplayLibraryIds = null, string? Warning = null);
