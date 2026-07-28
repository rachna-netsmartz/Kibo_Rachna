using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;

namespace Kibo.TestingFramework.Client;

/// <summary>
/// DelegatingHandler that instruments every outgoing request (Task 6):
///   - Timing is captured unconditionally (cheap, per the task requirements).
///   - A per-request correlation ID is generated and attached as
///     "x-correlation-id" for client-side log tracing. Note: Kibo.MockApi
///     does not read or echo this header — it exists purely so a test's
///     requests can be traced through our own logs, not as a server contract.
///   - Full header/body capture only happens when logging is enabled, so
///     normal test runs stay quiet and fast.
///
/// This is the seam that replaces "add a Console.WriteLine and re-run" —
/// diagnostics are attached to every response whether or not a test fails.
/// </summary>
public sealed class DiagnosticsHandler : DelegatingHandler
{
    internal static readonly HttpRequestOptionsKey<RequestDiagnostics> DiagnosticsKey = new("Kibo.Diagnostics");

    private readonly bool _enableBodyLogging;

    public DiagnosticsHandler(bool enableBodyLogging)
    {
        _enableBodyLogging = enableBodyLogging;
        InnerHandler = new HttpClientHandler();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var correlationId = Guid.NewGuid().ToString("N");
        request.Headers.Add("x-correlation-id", correlationId);

        var requestBody = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken);
        var requestLog = FormatRequest(request, requestBody);

        var stopwatch = Stopwatch.StartNew();
        var response = await base.SendAsync(request, cancellationToken);
        stopwatch.Stop();

        var rawResponseBody = response.Content is null
            ? string.Empty
            : await response.Content.ReadAsStringAsync(cancellationToken);

        // Rehydrate the content stream so KiboApiClient can still read/deserialize
        // it after we've consumed it here for logging purposes.
        var mediaType = response.Content?.Headers.ContentType?.MediaType ?? "application/json";
        response.Content = new StringContent(rawResponseBody, Encoding.UTF8, mediaType);

        var responseLog = FormatResponse(response, rawResponseBody);

        request.Options.Set(DiagnosticsKey, new RequestDiagnostics(
            CorrelationId: correlationId,
            ElapsedMs: stopwatch.ElapsedMilliseconds,
            RequestLog: requestLog,
            ResponseLog: responseLog,
            RawResponseBody: rawResponseBody));

        return response;
    }

    private string FormatRequest(HttpRequestMessage request, string? body)
    {
        var sb = new StringBuilder();
        sb.Append(request.Method).Append(' ').Append(request.RequestUri);

        if (_enableBodyLogging)
        {
            AppendHeaders(sb, request.Headers);
            if (!string.IsNullOrEmpty(body))
            {
                sb.Append(" | Body: ").Append(body);
            }
        }

        return sb.ToString();
    }

    private string FormatResponse(HttpResponseMessage response, string body)
    {
        var sb = new StringBuilder();
        sb.Append((int)response.StatusCode).Append(' ').Append(response.StatusCode);

        if (_enableBodyLogging)
        {
            AppendHeaders(sb, response.Headers);
            if (!string.IsNullOrEmpty(body))
            {
                sb.Append(" | Body: ").Append(body);
            }
        }

        return sb.ToString();
    }

    private static void AppendHeaders(StringBuilder sb, HttpHeaders headers)
    {
        foreach (var header in headers)
        {
            sb.Append(" | ").Append(header.Key).Append(": ").Append(string.Join(",", header.Value));
        }
    }
}

/// <summary>Diagnostics captured for a single request/response round-trip.</summary>
internal sealed record RequestDiagnostics(
    string CorrelationId,
    long ElapsedMs,
    string RequestLog,
    string ResponseLog,
    string RawResponseBody);
