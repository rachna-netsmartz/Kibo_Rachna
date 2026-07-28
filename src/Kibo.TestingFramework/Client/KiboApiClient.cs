using System.Net;
using System.Text;
using System.Text.Json;
using Kibo.TestingFramework.Configuration;
using Kibo.TestingFramework.Models;

namespace Kibo.TestingFramework.Client;

/// <summary>
/// Reusable HTTP client for the Kibo Fulfillment API.
///
/// Anti-patterns eliminated relative to the legacy suite (tests/Kibo.LegacyTests/OrderTests.cs):
///   - "new HttpClient()" per test method, never disposed (was lines 24, 60, 92, 143)
///     -&gt; one HttpClient is owned per KiboApiClient instance, shared across a
///        test class/fixture, disposed once via IDisposable.
///   - Hardcoded "http://localhost:5000" copy-pasted four times (lines 27, 63, 95, 146)
///     -&gt; resolved once via KiboApiOptions/KiboApiOptions.BaseUrl.
///   - "x-kibo-tenant" header logic duplicated in every test (lines 30, 98, 149)
///     -&gt; centralized here, with a per-call override for tests that need to omit it.
///   - Raw inline JSON string literals built by hand (lines 33-44, 68-79, 101-112)
///     -&gt; replaced by typed Order/LineItem models + System.Text.Json.
/// </summary>
public sealed class KiboApiClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly string? _defaultTenantId;

    public KiboApiClient(string? baseUrl = null, bool? enableLogging = null, string? defaultTenantId = null)
        : this(new KiboApiOptions(baseUrl, enableLogging, defaultTenantId))
    {
    }

    public KiboApiClient(KiboApiOptions options)
    {
        _defaultTenantId = options.DefaultTenantId;
        _httpClient = new HttpClient(new DiagnosticsHandler(options.EnableLogging))
        {
            BaseAddress = new Uri(options.BaseUrl)
        };
    }

    /// <summary>
    /// POST /v1/orders. Tenant resolution order: <paramref name="tenantOverride"/>
    /// &gt; a tenant already set on <paramref name="order"/> &gt; the client's default tenant.
    /// Pass <paramref name="tenantOverride"/> as "" (empty string) to intentionally
    /// omit the header, e.g. to exercise the 401 path.
    /// </summary>
    public Task<KiboApiResponse<Order>> CreateOrderAsync(Order order, string? tenantOverride = null, CancellationToken ct = default)
    {
        var tenantId = tenantOverride ?? (string.IsNullOrWhiteSpace(order.TenantId) ? _defaultTenantId : order.TenantId);

        var body = JsonSerializer.Serialize(order, JsonOptions);
        var request = new HttpRequestMessage(HttpMethod.Post, "v1/orders")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            request.Headers.Add("x-kibo-tenant", tenantId);
        }

        return SendAsync<Order>(request, ct);
    }

    /// <summary>GET /v1/orders/{id}.</summary>
    public Task<KiboApiResponse<Order>> GetOrderAsync(Guid orderId, string? tenantOverride = null, CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"v1/orders/{orderId}");

        var tenantId = tenantOverride ?? _defaultTenantId;
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            request.Headers.Add("x-kibo-tenant", tenantId);
        }

        return SendAsync<Order>(request, ct);
    }

    /// <summary>
    /// Escape hatch for edge-case tests (Task 4) that need to send malformed or
    /// non-model-shaped JSON, arbitrary headers, or omit fields a typed method
    /// would always populate. Returns the raw response body as-is (no JSON
    /// deserialization attempted).
    /// </summary>
    public async Task<KiboApiResponse<string>> PostRawAsync(
        string path,
        string rawJson,
        IDictionary<string, string>? headers = null,
        CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        };

        if (headers is not null)
        {
            foreach (var (key, value) in headers)
            {
                request.Headers.Add(key, value);
            }
        }

        var (statusCode, rawBody, diagnostics) = await SendCoreAsync(request, ct);
        return BuildResponse(statusCode, rawBody, rawBody, diagnostics);
    }

    private async Task<KiboApiResponse<T>> SendAsync<T>(HttpRequestMessage request, CancellationToken ct)
    {
        var (statusCode, rawBody, diagnostics) = await SendCoreAsync(request, ct);

        T? data = default;
        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                data = JsonSerializer.Deserialize<T>(rawBody, JsonOptions);
            }
            catch (JsonException)
            {
                // Body wasn't valid/expected JSON (e.g. an edge-case test hit an
                // unexpected error shape) — Data stays default; RawBody/ResponseLog
                // still let the assertion inspect what actually came back.
            }
        }

        return BuildResponse(statusCode, data, rawBody, diagnostics);
    }

    private async Task<(HttpStatusCode StatusCode, string RawBody, RequestDiagnostics? Diagnostics)> SendCoreAsync(
        HttpRequestMessage request, CancellationToken ct)
    {
        var response = await _httpClient.SendAsync(request, ct);
        request.Options.TryGetValue(DiagnosticsHandler.DiagnosticsKey, out var diagnostics);

        // DiagnosticsHandler always rehydrates response.Content after reading it,
        // so this is safe even when the handler already consumed the stream once.
        var rawBody = diagnostics?.RawResponseBody ?? await response.Content.ReadAsStringAsync(ct);

        return (response.StatusCode, rawBody, diagnostics);
    }

    private static KiboApiResponse<T> BuildResponse<T>(
        HttpStatusCode statusCode, T? data, string rawBody, RequestDiagnostics? diagnostics) => new()
    {
        StatusCode = statusCode,
        Data = data,
        RawBody = rawBody,
        ElapsedMs = diagnostics?.ElapsedMs ?? 0,
        CorrelationId = diagnostics?.CorrelationId ?? string.Empty,
        RequestLog = diagnostics?.RequestLog ?? string.Empty,
        ResponseLog = diagnostics?.ResponseLog ?? string.Empty
    };

    public void Dispose() => _httpClient.Dispose();
}
