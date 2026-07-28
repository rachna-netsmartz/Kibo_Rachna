using System.Net;
using Kibo.TestingFramework.Builders;
using Kibo.TestingFramework.Client;
using Kibo.TestingFramework.Polling;

namespace Kibo.LegacyTests;

/// <summary>
/// Refactored onto Kibo.TestingFramework (Task 1). Compared to the original:
///   - One shared <see cref="KiboApiClient"/> via <see cref="KiboApiClientFixture"/>
///     instead of a new HttpClient per test.
///   - No hardcoded base URL — resolved once inside KiboApiClient/KiboApiOptions.
///   - Orders built via <see cref="OrderBuilder"/> instead of inline JSON strings.
///   - Status-transition wait uses <see cref="Poller.WaitUntilAsync{T}"/>
///     instead of Thread.Sleep(6000).
/// </summary>
[Trait("Category", "Regression")]
public class OrderTests : IClassFixture<KiboApiClientFixture>
{
    private readonly KiboApiClient _client;

    public OrderTests(KiboApiClientFixture fixture)
    {
        _client = fixture.Client;
    }

    [Fact]
    [Trait("Category", "Smoke")]
    public async Task CreateOrder_ReturnsSuccess()
    {
        var order = new OrderBuilder().WithCustomerEmail("john.doe@example.com").Build();

        var response = await _client.CreateOrderAsync(order);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("Pending", response.Data?.Status);
    }

    [Fact]
    public async Task CreateOrder_WithoutTenantHeader_Returns401()
    {
        var order = new OrderBuilder().WithCustomerEmail("no-tenant@example.com").Build();

        // Empty (non-null) override tells the client to omit the x-kibo-tenant
        // header entirely, even though the builder already set one on the order.
        var response = await _client.CreateOrderAsync(order, tenantOverride: "");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task GetOrder_AfterCreation_StatusBecomesReadyForFulfillment()
    {
        var order = new OrderBuilder().WithCustomerEmail("status-check@example.com").Build();
        var created = await _client.CreateOrderAsync(order);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var orderId = created.Data!.Id;

        // The Mock API flips status to ReadyForFulfillment ~5s after creation.
        // Poller returns as soon as that happens instead of always waiting a
        // fixed 6s like the original Thread.Sleep(6000).
        var ready = await Poller.WaitUntilAsync(
            action: () => _client.GetOrderAsync(orderId),
            condition: r => r.Data?.Status == "ReadyForFulfillment");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("ReadyForFulfillment", ready.Data?.Status);
    }

    [Fact]
    [Trait("Category", "Smoke")]
    public async Task GetOrder_WithInvalidId_Returns404()
    {
        var response = await _client.GetOrderAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
