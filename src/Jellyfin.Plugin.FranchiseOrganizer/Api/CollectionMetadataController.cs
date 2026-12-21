using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>A search for a franchise collection's metadata.</summary>
/// <param name="Name">Name to search for.</param>
/// <param name="Year">Optional year.</param>
public record CollectionMetadataSearch(string? Name, int? Year = null);

/// <summary>Matches a franchise collection to a search result.</summary>
/// <param name="Match">The result, as the search returned it.</param>
/// <param name="ReplaceImages">Whether to replace images the collection already has (default true).</param>
public record CollectionMetadataApply(CollectionMatch? Match, bool ReplaceImages = true);

/// <summary>The TheTVDB list a collection stands for.</summary>
/// <param name="Id">List ID; empty or null removes it.</param>
public record TvdbListRequest(string? Id);

/// <summary>
/// The franchise collection's own Jellyfin metadata (Identify for collections): search the metadata providers, match, refresh or remove the match.
/// Administrators only; only the franchise's own collection is ever changed.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[FranchiseExceptionFilter]
[Route("FranchiseOrganizer/Admin/Franchises/{id}/CollectionMetadata")]
[Produces("application/json")]
public class CollectionMetadataController : ControllerBase
{
    private readonly CollectionMetadataService _service;

    /// <summary>Initializes a new instance of the <see cref="CollectionMetadataController"/> class.</summary>
    /// <param name="service">Service.</param>
    public CollectionMetadataController(CollectionMetadataService service) => _service = service;

    /// <summary>What the collection's metadata holds now.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>The status.</returns>
    [HttpGet]
    public async Task<ActionResult<CollectionMetadataStatus>> Get(Guid id) => await _service.StatusAsync(id).ConfigureAwait(false);

    /// <summary>Searches the metadata providers (TMDB) for collections, as Identify does.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">What to search for.</param>
    /// <returns>The results, best first.</returns>
    [HttpPost("Search")]
    public async Task<ActionResult<IReadOnlyList<CollectionMatch>>> Search(Guid id, [FromBody] CollectionMetadataSearch request)
        => (await _service.SearchAsync(id, request?.Name, request?.Year, HttpContext.RequestAborted).ConfigureAwait(false)).ToList();

    /// <summary>Matches the collection to a search result and downloads its metadata and images. The collection keeps the franchise's name.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">The chosen result.</param>
    /// <returns>The status afterwards.</returns>
    [HttpPost("Apply")]
    public async Task<ActionResult<CollectionMetadataStatus>> Apply(Guid id, [FromBody] CollectionMetadataApply request)
        => await _service.ApplyAsync(id, request?.Match, request?.ReplaceImages ?? true, CancellationToken.None).ConfigureAwait(false);

    /// <summary>Downloads the matched collection's metadata and images again.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>The status afterwards.</returns>
    [HttpPost("Refresh")]
    public async Task<ActionResult<CollectionMetadataStatus>> Refresh(Guid id) => await _service.RefreshAsync(id, CancellationToken.None).ConfigureAwait(false);

    /// <summary>What the franchise's members say about the collections they belong to: TMDB collections, and TheTVDB lists when that plugin is installed.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>The suggestions.</returns>
    [HttpGet("Suggestions")]
    public async Task<ActionResult<CollectionSuggestions>> Suggestions(Guid id) => await _service.SuggestionsAsync(id).ConfigureAwait(false);

    /// <summary>Saves the TheTVDB list the collection stands for (an ID on the collection; nothing is downloaded), or removes it with an empty ID.</summary>
    /// <param name="id">Franchise.</param>
    /// <param name="request">The list.</param>
    /// <returns>The status afterwards.</returns>
    [HttpPut("TvdbList")]
    public async Task<ActionResult<CollectionMetadataStatus>> SetTvdbList(Guid id, [FromBody] TvdbListRequest request)
        => await _service.SetTvdbListAsync(id, request?.Id, CancellationToken.None).ConfigureAwait(false);

    /// <summary>Removes the match with its description and images, and locks the collection again.</summary>
    /// <param name="id">Franchise.</param>
    /// <returns>The status afterwards.</returns>
    [HttpDelete]
    public async Task<ActionResult<CollectionMetadataStatus>> Forget(Guid id) => await _service.ForgetAsync(id, CancellationToken.None).ConfigureAwait(false);
}
