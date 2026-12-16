namespace Jellyfin.Plugin.FranchiseOrganizer.Services;

/// <summary>Why an operation was refused.</summary>
public enum FranchiseError
{
    /// <summary>The request is invalid (400).</summary>
    Invalid,

    /// <summary>No such franchise (404).</summary>
    NotFound,

    /// <summary>If-Match is missing (428).</summary>
    PreconditionRequired,

    /// <summary>If-Match is stale (412).</summary>
    PreconditionFailed,

    /// <summary>The current state forbids the operation, such as BoxSet ownership (409).</summary>
    Conflict,

    /// <summary>Too many requests of an expensive kind are running (429).</summary>
    Busy,

    /// <summary>An outside service (the community template collection) could not be read (502).</summary>
    Unavailable
}

/// <summary>An expected refusal, mapped to an HTTP status.</summary>
public sealed class FranchiseException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="FranchiseException"/> class.</summary>
    /// <param name="error">Kind.</param>
    /// <param name="message">Message safe to return to the caller.</param>
    public FranchiseException(FranchiseError error, string message)
        : base(message)
    {
        Error = error;
    }

    /// <summary>Gets the kind.</summary>
    public FranchiseError Error { get; }
}
