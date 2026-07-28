using System.Net;
using Kibo.TestingFramework.Builders;
using Kibo.TestingFramework.Client;

namespace Kibo.LegacyTests;

/// <summary>
/// Task 4 — AI-assisted destructive / edge-case coverage against Kibo.MockApi,
/// implemented entirely through Kibo.TestingFramework (OrderBuilder, KiboApiClient,
/// KiboApiResponse&lt;T&gt; diagnostics) rather than hand-rolled raw HTTP calls.
///
/// Each test documents Expected vs. Actual behavior. Where the API accepts input
/// a real fulfillment system should reject, the comment is tagged "// BUG:" —
/// these aren't test failures (the API's actual, current behavior is what's
/// asserted), they're findings for a bug report. Where the API already behaves
/// correctly, the comment is tagged "// OK:".
///
/// Scope note on the DoS-vector tests: these send a single large-but-bounded
/// payload to our own local Mock API instance to check for a performance cliff
/// or crash — not a flood/volumetric attack. That stays within what's
/// appropriate for authorized testing of a service we own and are running locally.
/// </summary>
[Trait("Category", "EdgeCase")]
public class OrderEdgeCaseTests : IClassFixture<KiboApiClientFixture>
{
    private const string EdgeCaseTenant = "tenant-edge-case";
    private readonly KiboApiClient _client;

    public OrderEdgeCaseTests(KiboApiClientFixture fixture)
    {
        _client = fixture.Client;
    }

    [Fact]
    [Trait("Category", "Security")]
    public async Task SqlInjectionAttempt_InTenantHeader_IsTreatedAsOpaqueString()
    {
        var order = new OrderBuilder().Build();
        const string injection = "' OR '1'='1'; DROP TABLE Orders; --";

        var response = await _client.CreateOrderAsync(order, tenantOverride: injection);

        // OK: Kibo.MockApi has no database — the tenant header is stored verbatim
        // as a string (OrderStore is an in-memory ConcurrentDictionary), so there's
        // no injection surface here today. This test exists as a regression guard:
        // if TenantId is ever used to build a query/command string, an unescaped
        // value like this must not be treated as anything but data.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(injection, response.Data?.TenantId);
    }

    [Fact]
    [Trait("Category", "Security")]
    public async Task SqlInjectionAttempt_InProductCode_IsTreatedAsOpaqueString()
    {
        const string injection = "SKU-1'; DROP TABLE Orders; --";
        var order = new OrderBuilder()
            .WithItems(0)
            .WithItem(li => li.WithProductCode(injection))
            .Build();

        var response = await _client.CreateOrderAsync(order);

        // OK: same reasoning as the tenant-header case — no DB, stored as data.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(injection, response.Data?.LineItems.Single().ProductCode);
    }

    [Fact]
    [Trait("Category", "Security")]
    public async Task XssPayload_InCustomerEmail_IsStoredAndReturnedAsPlainData()
    {
        const string xssPayload = "<script>alert('xss')</script>@example.com";
        var order = new OrderBuilder().WithCustomerEmail(xssPayload).Build();

        var response = await _client.CreateOrderAsync(order);

        // OK, with a caveat: this is a JSON API, not an HTML-rendering surface,
        // so returning the payload verbatim in a JSON field is not itself an XSS
        // vulnerability here. It WOULD become one the moment any consumer (an
        // admin dashboard, an email template, etc.) renders CustomerEmail into
        // HTML without escaping — worth flagging to whoever builds that consumer,
        // since the API performs no output sanitization to catch it for them.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(xssPayload, response.Data?.CustomerEmail);
    }

    [Theory]
    [InlineData(-10.00, 1)]   // negative price
    [InlineData(29.99, 0)]    // zero quantity
    [InlineData(-5.00, -3)]   // both negative
    public async Task LineItem_WithInvalidPricingOrQuantity_IsAcceptedWithoutValidation(decimal unitPrice, int quantity)
    {
        var order = new OrderBuilder()
            .WithItems(0)
            .WithItem(li => li.WithUnitPrice(unitPrice).WithQuantity(quantity))
            .Build();

        var response = await _client.CreateOrderAsync(order);

        // BUG: Order/LineItem have no business-rule validation — negative prices,
        // negative/zero quantities are all accepted and persisted as-is. A real
        // fulfillment API should reject these with 400 Bad Request.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(unitPrice, response.Data?.LineItems.Single().UnitPrice);
        Assert.Equal(quantity, response.Data?.LineItems.Single().Quantity);
    }

    [Fact]
    public async Task EmptyLineItemsArray_IsAcceptedWithoutValidation()
    {
        var order = new OrderBuilder().WithItems(0).Build();

        var response = await _client.CreateOrderAsync(order);

        // BUG: an order with zero line items is nonsensical for a fulfillment
        // system, but nothing rejects it. Should plausibly be 400.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Empty(response.Data?.LineItems ?? []);
    }

    [Fact]
    public async Task MissingCustomerEmailField_IsAcceptedWithoutValidation()
    {
        const string bodyMissingCustomerEmail = """
        {
            "lineItems": [ { "productCode": "SKU-100", "quantity": 1, "unitPrice": 10.00 } ]
        }
        """;

        var response = await _client.PostRawAsync(
            "v1/orders",
            bodyMissingCustomerEmail,
            headers: new Dictionary<string, string> { ["x-kibo-tenant"] = EdgeCaseTenant });

        // BUG: CustomerEmail has no [Required] validation attribute, so omitting
        // it entirely still succeeds — the model default (empty string) is
        // silently persisted instead of the request being rejected.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains("\"customerEmail\":\"\"", response.RawBody);
    }

    [Fact]
    public async Task MalformedJsonSyntax_ReturnsClientErrorNotServerError()
    {
        const string brokenJson = """{ "customerEmail": "broken@example.com", "lineItems": [ { "productCode": "SKU-1" """; // unterminated

        var response = await _client.PostRawAsync(
            "v1/orders",
            brokenJson,
            headers: new Dictionary<string, string> { ["x-kibo-tenant"] = EdgeCaseTenant });

        // OK: ASP.NET Core's model binding rejects unparseable JSON with 400
        // before it ever reaches the controller — genuinely malformed input is
        // handled correctly, in contrast to the semantically-invalid-but-well-formed
        // cases above.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    [Trait("Category", "Performance")]
    [Trait("Speed", "Slow")]
    public async Task ExtremelyLongCustomerEmail_DoesNotDegradeOrCrash()
    {
        var oversizedEmail = new string('a', 100_000) + "@example.com";
        var order = new OrderBuilder().WithCustomerEmail(oversizedEmail).Build();

        var response = await _client.CreateOrderAsync(order);

        // BUG: no maximum length enforced on CustomerEmail. Not exploitable as a
        // real DoS with a single 100KB field, but the absence of ANY upper bound
        // is the underlying issue — nothing stops a much larger value.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.ElapsedMs < 5000, $"Oversized-field request took {response.ElapsedMs}ms — possible performance cliff");
    }

    [Fact]
    [Trait("Category", "Performance")]
    [Trait("Speed", "Slow")]
    public async Task LargeLineItemsArray_DoesNotDegradeOrCrash()
    {
        var order = new OrderBuilder().WithItems(5_000).Build();

        var response = await _client.CreateOrderAsync(order);

        // BUG: no cap on line-item count either — a single request can carry an
        // unbounded array. 5,000 items here is a deliberately safe, bounded probe
        // (not a flood/volumetric attack) that already shows there's no server-side
        // limit at all, which is the actual finding worth reporting.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(5_000, response.Data?.LineItems.Count);
        Assert.True(response.ElapsedMs < 5000, $"Large-array request took {response.ElapsedMs}ms — possible performance cliff");
    }

    [Fact]
    public async Task UnicodeAndSpecialCharacters_InCustomerEmail_RoundTripCorrectly()
    {
        const string unicodeEmail = "tëst+😀_مرحبا@example.com";
        var order = new OrderBuilder().WithCustomerEmail(unicodeEmail).Build();

        var response = await _client.CreateOrderAsync(order);

        // OK: System.Text.Json round-trips Unicode (accents, emoji, RTL script)
        // correctly on both the request and response side — no mangling observed.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(unicodeEmail, response.Data?.CustomerEmail);
    }
}
