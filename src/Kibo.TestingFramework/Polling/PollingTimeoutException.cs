namespace Kibo.TestingFramework.Polling;

/// <summary>
/// Thrown when <see cref="Poller.WaitUntilAsync{T}"/> exceeds its timeout
/// without the condition being satisfied. The message always includes the
/// last observed state, so a failing test is self-diagnosing without
/// needing a re-run with extra logging bolted on.
/// </summary>
public sealed class PollingTimeoutException : Exception
{
    public PollingTimeoutException(string message) : base(message)
    {
    }
}
