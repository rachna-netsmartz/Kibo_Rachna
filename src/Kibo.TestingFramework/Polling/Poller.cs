using System.Diagnostics;
using System.Text.Json;

namespace Kibo.TestingFramework.Polling;

/// <summary>
/// Generic async wait-until utility.
///
/// Anti-pattern eliminated: <c>Thread.Sleep(6000)</c> in
/// tests/Kibo.LegacyTests/OrderTests.cs:130, which always burns the full
/// fixed duration even though the Mock API's status transition happens at
/// exactly 5s — and would silently under-wait if the server were ever
/// slower. This polls at a short interval and returns the moment the
/// condition is satisfied, with a bounded, configurable ceiling.
///
/// Not order-specific: <paramref name="action"/>/<paramref name="condition"/>
/// are plain generic delegates, so this works for any async poll-until-true
/// scenario, not just <c>GetOrderAsync</c>.
/// </summary>
public static class Poller
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Repeatedly invokes <paramref name="action"/> until <paramref name="condition"/>
    /// returns true, or <paramref name="timeout"/> elapses.
    /// </summary>
    /// <param name="action">The async operation to poll, e.g. <c>() => client.GetOrderAsync(id)</c>.</param>
    /// <param name="condition">Predicate evaluated against each result, e.g. <c>r => r.Data.Status == "ReadyForFulfillment"</c>.</param>
    /// <param name="interval">Delay between polls. Defaults to 500ms.</param>
    /// <param name="timeout">Overall time budget before giving up. Defaults to 15s.</param>
    /// <param name="cancellationToken">Checked before every poll and passed into the delay between polls; does not automatically cancel a slow <paramref name="action"/> invocation itself.</param>
    /// <returns>The first result for which <paramref name="condition"/> is true.</returns>
    /// <exception cref="PollingTimeoutException">The condition was never satisfied within <paramref name="timeout"/>. The message includes the last observed value.</exception>
    public static async Task<T> WaitUntilAsync<T>(
        Func<Task<T>> action,
        Func<T, bool> condition,
        TimeSpan? interval = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(condition);

        var pollInterval = interval ?? DefaultInterval;
        var pollTimeout = timeout ?? DefaultTimeout;

        if (pollInterval < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), interval, "Polling interval cannot be negative.");
        }

        if (pollTimeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Polling timeout cannot be negative.");
        }

        var stopwatch = Stopwatch.StartNew();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var observed = await action().ConfigureAwait(false);

            // Check first, wait second — the condition can be satisfied on
            // the very first poll, in which case we return immediately
            // rather than always paying at least one interval of delay.
            if (condition(observed))
            {
                return observed;
            }

            if (stopwatch.Elapsed >= pollTimeout)
            {
                throw new PollingTimeoutException(BuildTimeoutMessage(pollTimeout, pollInterval, stopwatch.Elapsed, observed));
            }

            var remaining = pollTimeout - stopwatch.Elapsed;
            var delay = remaining < pollInterval ? remaining : pollInterval;
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static string BuildTimeoutMessage<T>(TimeSpan timeout, TimeSpan interval, TimeSpan elapsed, T lastObserved) =>
        $"Polling timed out after {elapsed.TotalSeconds:F1}s " +
        $"(timeout: {timeout.TotalSeconds:F1}s, interval: {interval.TotalMilliseconds:F0}ms). " +
        $"Last observed state: {Describe(lastObserved)}";

    private static string Describe<T>(T value)
    {
        if (value is null)
        {
            return "null";
        }

        try
        {
            return JsonSerializer.Serialize(value);
        }
        catch (NotSupportedException)
        {
            // Value isn't cleanly JSON-serializable (e.g. contains a delegate
            // or unsupported type) — fall back rather than let diagnostics
            // formatting itself throw.
            return value.ToString() ?? value.GetType().Name;
        }
    }
}
