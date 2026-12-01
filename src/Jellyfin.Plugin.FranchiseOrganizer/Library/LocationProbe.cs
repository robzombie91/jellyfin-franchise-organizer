using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Library;

/// <summary>Whether the library location that held a path can currently be read.</summary>
public enum LocationState
{
    /// <summary>The location is readable, or the path belongs to no library.</summary>
    Available,

    /// <summary>The location is absent, empty or not answering, as when a drive is not mounted.</summary>
    Unavailable
}

/// <summary>
/// Answers whether storage is readable without ever waiting for it indefinitely. A check on a hung mount
/// cannot be cancelled, so it runs on its own thread; there is at most one per location and a few in total.
/// </summary>
public sealed class LocationProbe
{
    /// <summary>Most checks that may be stuck at once.</summary>
    public const int MaxOutstanding = 4;

    private readonly object _sync = new();
    private readonly Dictionary<string, Check> _running = new(StringComparer.Ordinal);
    private readonly ILibraryGateway _library;
    private readonly TimeSpan _timeout;
    private readonly ILogger<LocationProbe> _logger;

    /// <summary>Initializes a new instance of the <see cref="LocationProbe"/> class.</summary>
    /// <param name="library">Library lookups.</param>
    /// <param name="timeout">Longest time to wait for storage.</param>
    /// <param name="logger">Logger.</param>
    public LocationProbe(ILibraryGateway library, TimeSpan timeout, ILogger<LocationProbe> logger)
    {
        _library = library;
        _timeout = timeout;
        _logger = logger;
    }

    /// <summary>Checks the library location containing a path. For diagnostics only. Never throws.</summary>
    /// <param name="path">Stored path of a reference.</param>
    /// <returns>State. A check that cannot complete in time counts as unavailable.</returns>
    public async Task<LocationState> CheckAsync(string path)
    {
        string? location;
        try
        {
            location = _library.FindLocation(path);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not determine the library location of a reference");
            return LocationState.Unavailable;
        }

        if (location is null)
        {
            return LocationState.Available;
        }

        Check? check;
        lock (_sync)
        {
            if (!_running.TryGetValue(location, out check))
            {
                if (_running.Count >= MaxOutstanding)
                {
                    _logger.LogWarning("{Count} storage checks are still waiting; not starting another", _running.Count);
                    return LocationState.Unavailable;
                }

                check = Start(location);
            }
        }

        var remaining = _timeout - check.Elapsed.Elapsed;
        if (!check.Result.IsCompleted)
        {
            // A check that already overran is not waited for again.
            if (remaining <= TimeSpan.Zero)
            {
                return LocationState.Unavailable;
            }

            using var timer = new CancellationTokenSource();
            if (await Task.WhenAny(check.Result, Task.Delay(remaining, timer.Token)).ConfigureAwait(false) != check.Result)
            {
                _logger.LogWarning("Storage at {Location} did not answer within {Seconds} s; treating it as unavailable", location, _timeout.TotalSeconds);
                return LocationState.Unavailable;
            }

            await timer.CancelAsync().ConfigureAwait(false);
        }

        return await check.Result.ConfigureAwait(false) ? LocationState.Available : LocationState.Unavailable;
    }

    // Called with the lock held. A dedicated thread, so a stuck check cannot starve the shared pool.
    private Check Start(string location)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var check = new Check(completion.Task, Stopwatch.StartNew());
        var thread = new Thread(() =>
        {
            var readable = false;
            try
            {
                readable = _library.IsLocationReadable(location);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read storage at {Location}", location);
            }
            finally
            {
                lock (_sync)
                {
                    _running.Remove(location);
                }

                completion.SetResult(readable);
            }
        })
        {
            IsBackground = true,
            Name = "FranchiseOrganizer storage check"
        };
        _running.Add(location, check);
        thread.Start();
        return check;
    }

    private sealed record Check(Task<bool> Result, Stopwatch Elapsed);
}
