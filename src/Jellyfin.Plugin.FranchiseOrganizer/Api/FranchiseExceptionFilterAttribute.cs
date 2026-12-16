using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.FranchiseOrganizer.Api;

/// <summary>Maps expected refusals to HTTP statuses.</summary>
public sealed class FranchiseExceptionFilterAttribute : ExceptionFilterAttribute
{
    /// <summary>The status for a refusal.</summary>
    /// <param name="error">Kind.</param>
    /// <returns>HTTP status.</returns>
    public static int StatusFor(FranchiseError error) => error switch
    {
        FranchiseError.Invalid => StatusCodes.Status400BadRequest,
        FranchiseError.NotFound => StatusCodes.Status404NotFound,
        FranchiseError.PreconditionRequired => StatusCodes.Status428PreconditionRequired,
        FranchiseError.PreconditionFailed => StatusCodes.Status412PreconditionFailed,
        FranchiseError.Busy => StatusCodes.Status429TooManyRequests,
        FranchiseError.Unavailable => StatusCodes.Status502BadGateway,
        _ => StatusCodes.Status409Conflict
    };

    /// <inheritdoc />
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is FranchiseException refusal)
        {
            var status = StatusFor(refusal.Error);
            context.Result = new ObjectResult(new ProblemDetails { Status = status, Detail = refusal.Message }) { StatusCode = status };
            context.ExceptionHandled = true;
        }
    }
}
