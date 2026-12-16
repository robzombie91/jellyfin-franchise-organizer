using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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
            // Logged so a refusal the page shows (or fails to show) can be found in the server log.
            context.HttpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger<FranchiseExceptionFilterAttribute>()
                .LogInformation("Franchise Organizer refused {Method} {Path} with {Status}: {Reason}", context.HttpContext.Request.Method, context.HttpContext.Request.Path, status, refusal.Message);
            context.Result = new ObjectResult(new ProblemDetails { Status = status, Detail = refusal.Message }) { StatusCode = status };
            context.ExceptionHandled = true;
        }
    }
}
