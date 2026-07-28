using System.Net;

namespace Kibo.TestingFramework.Client;

/// <summary>
/// Wraps every API call with its deserialized data alongside diagnostics
/// (Task 6) — so a failing assertion never needs the test to be re-run with
/// extra logging bolted on after the fact; the evidence is already attached.
/// </summary>
public sealed class KiboApiResponse<T>
{
    public required HttpStatusCode StatusCode { get; init; }
    public T? Data { get; init; }
    public required string RawBody { get; init; }

    /// <summary>Elapsed request time in milliseconds. Always captured, regardless of the logging toggle.</summary>
    public required long ElapsedMs { get; init; }

    /// <summary>Client-generated correlation ID sent as the "x-correlation-id" header on this request.</summary>
    public required string CorrelationId { get; init; }

    /// <summary>Formatted request line, populated with headers/body only when logging is enabled.</summary>
    public required string RequestLog { get; init; }

    /// <summary>Formatted response line, populated with headers/body only when logging is enabled.</summary>
    public required string ResponseLog { get; init; }

    public bool IsSuccess => (int)StatusCode is >= 200 and < 300;
}
