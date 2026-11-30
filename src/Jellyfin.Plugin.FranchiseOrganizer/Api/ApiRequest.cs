using System.Security.Claims;
using Jellyfin.Plugin.FranchiseOrganizer.Services;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Shared request handling.</summary>
public static class ApiRequest
{
    /// <summary>Claim in which Jellyfin's authentication puts the user ID. API keys have none.</summary>
    public const string UserIdClaim = "Jellyfin-UserId";

    /// <summary>Largest page a caller may request.</summary>
    public const int MaxLimit = 200;

    /// <summary>The authenticated user, never a client-supplied parameter (D-012).</summary>
    /// <param name="principal">Request principal.</param>
    /// <returns>User ID, or null.</returns>
    public static Guid? UserId(ClaimsPrincipal principal)
        => Guid.TryParse(principal.FindFirst(UserIdClaim)?.Value, out var id) && id != Guid.Empty ? id : null;

    /// <summary>Rejects out-of-range paging.</summary>
    /// <param name="startIndex">Offset.</param>
    /// <param name="limit">Page size.</param>
    public static void CheckPaging(int startIndex, int limit)
    {
        if (startIndex < 0 || limit is < 1 or > MaxLimit)
        {
            throw new FranchiseException(FranchiseError.Invalid, $"startIndex must be 0 or more and limit between 1 and {MaxLimit}.");
        }
    }
}
