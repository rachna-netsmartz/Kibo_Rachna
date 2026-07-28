using System.Net;
using Kibo.TestingFramework.Builders;
using Kibo.TestingFramework.Client;

namespace Kibo.LegacyTests;

/// <summary>
/// Task 6 — demonstrates the observability already built into
/// Kibo.TestingFramework's client (Step 1's DiagnosticsHandler): timing is
/// always captured, every response carries a correlation ID, and full
/// request/response logging is available but off by default. This is what
/// makes a CI failure like "Expected: 201, Actual: 500" self-diagnosing
/// without needing to re-run the test with extra logging bolted on.
/// </summary>
[Trait("Category", "Observability")]
public class ObservabilityTests : IClassFixture<KiboApiClientFixture>
{
    private readonly KiboApiClient _client;

    public ObservabilityTests(KiboApiClientFixture fixture)
    {
        _client = fixture.Client;
    }

    /// <summary>The Task 6-required timing assertion.</summary>
    [Fact]
    public async Task CreateOrder_RespondsWithinExpectedTime()
    {
        var order = new OrderBuilder().Build();

        var response = await _client.CreateOrderAsync(order);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        // Mock API's create path is in-memory with no external I/O, so 500ms
        // is a generous bound — this is the kind of assertion the framework
        // makes possible without any test-specific timing/stopwatch code.
        Assert.True(response.ElapsedMs < 500, $"Order creation took {response.ElapsedMs}ms, expected under 500ms");
    }

    [Fact]
    public async Task EveryResponse_CarriesTimingAndCorrelationId_RegardlessOfOutcome()
    {
        // Even a "failure" from the test's perspective (404) must still be
        // self-diagnosing: timing and a correlation id are always populated,
        // not just on the happy path.
        var response = await _client.GetOrderAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.ElapsedMs >= 0);
        Assert.False(string.IsNullOrWhiteSpace(response.CorrelationId));
    }

    [Fact]
    public async Task TwoRequests_GetDistinctCorrelationIds()
    {
        var first = await _client.GetOrderAsync(Guid.NewGuid());
        var second = await _client.GetOrderAsync(Guid.NewGuid());

        Assert.NotEqual(first.CorrelationId, second.CorrelationId);
    }

    [Fact]
    public async Task LoggingDisabledByDefault_RequestAndResponseLogsOmitBody()
    {
        // Explicit client (not the shared fixture) so the logging toggle for
        // THIS test is unambiguous regardless of ambient KIBO_TEST_LOGGING.
        using var quietClient = new KiboApiClient(enableLogging: false, defaultTenantId: "tenant-observability");
        var order = new OrderBuilder().WithCustomerEmail("quiet@example.com").Build();

        var response = await quietClient.CreateOrderAsync(order);

        // Off by default: log lines still exist (method/URL/status) but omit
        // headers/body, keeping normal test output clean and secret-free.
        Assert.DoesNotContain("quiet@example.com", response.RequestLog);
        Assert.DoesNotContain("quiet@example.com", response.ResponseLog);
    }

    [Fact]
    public async Task LoggingEnabled_RequestAndResponseLogsIncludeBody()
    {
        using var verboseClient = new KiboApiClient(enableLogging: true, defaultTenantId: "tenant-observability");
        var order = new OrderBuilder().WithCustomerEmail("verbose@example.com").Build();

        var response = await verboseClient.CreateOrderAsync(order);

        // Toggled on: full request/response bodies available for debugging.
        Assert.Contains("verbose@example.com", response.RequestLog);
        Assert.Contains("verbose@example.com", response.ResponseLog);
    }
}
