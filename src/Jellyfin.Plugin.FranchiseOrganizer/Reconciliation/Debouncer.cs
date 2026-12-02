using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FranchiseOrganizer.Reconciliation;

/// <summary>
/// Runs an action once triggers have been quiet for a delay, but not while the server is busy.
/// A continuous stream of triggers postpones it by at most five delays.
/// </summary>
public sealed class Debouncer : IDisposable
{
    private readonly object _sync = new();
    private readonly Func<Task> _action;
    private readonly Func<bool> _busy;
    private readonly Func<TimeSpan> _delay;
    private readonly ILogger _logger;
    private readonly Timer _timer;
    private long? _firstTrigger;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="Debouncer"/> class.</summary>
    /// <param name="action">Action.</param>
    /// <param name="busy">Whether to wait longer, such as during a library scan.</param>
    /// <param name="delay">Quiet period.</param>
    /// <param name="logger">Logger.</param>
    public Debouncer(Func<Task> action, Func<bool> busy, Func<TimeSpan> delay, ILogger logger)
    {
        _action = action;
        _busy = busy;
        _delay = delay;
        _logger = logger;
        _timer = new Timer(_ => _ = FireAsync());
    }

    /// <summary>Requests a run.</summary>
    public void Trigger()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            var now = Environment.TickCount64;
            _firstTrigger ??= now;
            var delay = (long)_delay().TotalMilliseconds;
            var due = Math.Min(delay, Math.Max(0, _firstTrigger.Value + (5 * delay) - now));
            _timer.Change(due, Timeout.Infinite);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _timer.Dispose();
        }
    }

    private async Task FireAsync()
    {
        try
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                if (_busy())
                {
                    _timer.Change(_delay(), Timeout.InfiniteTimeSpan);
                    return;
                }

                _firstTrigger = null;
            }

            await _action().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutdown: nothing to report.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delayed reconciliation failed");
        }
    }
}
