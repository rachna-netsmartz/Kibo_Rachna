# Kibo.TestingFramework

A small, dependency-free .NET 10 class library that centralizes HTTP access, test data construction, and async polling for tests exercising the Kibo Fulfillment API — replacing the copy-pasted `HttpClient`/JSON/`Thread.Sleep` patterns found in `Kibo.LegacyTests`.

## Contents

| Namespace | Type | Responsibility |
|---|---|---|
| `Kibo.TestingFramework.Client` | `KiboApiClient` | Owns one `HttpClient`, exposes typed `CreateOrderAsync` / `GetOrderAsync`, plus `PostRawAsync` for edge-case payloads. |
| `Kibo.TestingFramework.Client` | `KiboApiResponse<T>` | Status code, deserialized `Data`, raw body, and diagnostics for every call. |
| `Kibo.TestingFramework.Client` | `DiagnosticsHandler` | `DelegatingHandler` that times every request and stamps it with a correlation ID. |
| `Kibo.TestingFramework.Configuration` | `KiboApiOptions` | Resolves base URL / logging / tenant, in order: explicit arg > env var > default. |
| `Kibo.TestingFramework.Models` | `Order`, `LineItem` | Client-side DTOs mirroring the API's wire shape. |
| `Kibo.TestingFramework.Builders` | `OrderBuilder`, `LineItemBuilder` | Fluent, one-line construction of valid (or deliberately invalid) test payloads. |
| `Kibo.TestingFramework.Polling` | `Poller`, `PollingTimeoutException` | Generic async wait-until-condition helper. |

## Architectural Decisions

**One `HttpClient` per `KiboApiClient`, shared via a test fixture.**
Legacy tests created a `new HttpClient()` per test method and never disposed it. `KiboApiClient` owns a single `HttpClient` for its lifetime and implements `IDisposable`; tests share one instance per class through `IClassFixture<KiboApiClientFixture>` ([KiboApiClientFixture.cs](../../tests/Kibo.LegacyTests/KiboApiClientFixture.cs)).

**Config resolution has one path, with a clear precedence.**
`KiboApiOptions` resolves `BaseUrl` (`KIBO_API_BASE_URL`), `EnableLogging` (`KIBO_TEST_LOGGING`), and `DefaultTenantId` in the order **constructor argument > environment variable > default**. This replaces four hardcoded `http://localhost:5000` literals scattered across the legacy suite with a single spot to change.

**Diagnostics are captured unconditionally; body logging is opt-in.**
`DiagnosticsHandler` is a `DelegatingHandler` inserted under the `HttpClient`. Every request gets an `x-correlation-id` header (client-side only — `Kibo.MockApi` doesn't echo it) and elapsed time is always measured. Full header/body capture only happens when `EnableLogging` is on, so normal test runs stay fast and quiet, but a failing assertion in CI is self-diagnosing without a re-run.

**Response wrapper carries evidence, not just data.**
`KiboApiResponse<T>` bundles `StatusCode`, `Data`, `RawBody`, `ElapsedMs`, `CorrelationId`, `RequestLog`, and `ResponseLog` together, so assertions on outcome and assertions on observability draw from the same object.

**Builders default to valid, everything is overridable, and validation is deliberately absent.**
`new OrderBuilder().Build()` produces a fully valid order with randomized data (`RandomData`, using `Random.Shared` — thread-safe for parallel test runs). Builders do not reject negative quantities/prices or empty carts: edge-case tests need to construct exactly those "invalid" shapes to observe how the API actually responds to them.

**Polling replaces fixed sleeps with a bounded, condition-based wait.**
`Poller.WaitUntilAsync` is generic over any `Func<Task<T>>` / `Func<T, bool>` pair — not tied to orders — and checks the condition before delaying, so it returns immediately if already satisfied instead of always paying a fixed `Thread.Sleep`. Timeouts throw `PollingTimeoutException` with the last observed state serialized into the message.

**`Order`/`LineItem` are intentionally separate from `Kibo.MockApi`'s models.**
The framework talks to the API only over HTTP and deserializes its own DTOs, the way a real test suite would against a deployed service — it does not reference the API project's internal types.

## Usage Guide

### Reference the library

```bash
dotnet add tests/Kibo.LegacyTests/Kibo.LegacyTests.csproj reference src/Kibo.TestingFramework/Kibo.TestingFramework.csproj
```

### Share a client across a test class

```csharp
public sealed class KiboApiClientFixture : IDisposable
{
    public KiboApiClient Client { get; } = new();
    public void Dispose() => Client.Dispose();
}

public class OrderTests : IClassFixture<KiboApiClientFixture>
{
    private readonly KiboApiClient _client;
    public OrderTests(KiboApiClientFixture fixture) => _client = fixture.Client;
}
```

### Build and create an order

```csharp
var order = new OrderBuilder()
    .WithCustomerEmail("test@kibo.com")
    .WithItems(2)                 // 2 randomly generated line items
    .ForTenant("tenant-xyz")
    .Build();

var response = await _client.CreateOrderAsync(order);

Assert.Equal(HttpStatusCode.Created, response.StatusCode);
Assert.True(response.ElapsedMs < 500);
```

### Construct edge cases

```csharp
// Empty cart
var emptyOrder = new OrderBuilder().WithItems(0).Build();

// Negative quantity — builders don't validate, so this is allowed through
var badItem = new LineItemBuilder().WithQuantity(-1).Build();
var order = new OrderBuilder().WithItem(badItem).Build();

// Arbitrary/malformed JSON, bypassing the typed model entirely
var response = await _client.PostRawAsync("v1/orders", "{ \"invalid\": true }");
```

### Poll instead of sleeping

```csharp
var ready = await Poller.WaitUntilAsync(
    action: () => _client.GetOrderAsync(orderId),
    condition: r => r.Data?.Status == "ReadyForFulfillment",
    interval: TimeSpan.FromMilliseconds(500),
    timeout: TimeSpan.FromSeconds(15));
```

### Configure the client

```csharp
// Explicit config
var client = new KiboApiClient(baseUrl: "http://localhost:5000", enableLogging: true, defaultTenantId: "tenant-1");

// Or via environment variables (picked up when the argument is omitted)
// KIBO_API_BASE_URL=http://localhost:5000
// KIBO_TEST_LOGGING=true
var client = new KiboApiClient();
```

### Inspect diagnostics on any response

```csharp
var response = await _client.GetOrderAsync(orderId);

response.CorrelationId  // unique per request, for tracing through logs
response.ElapsedMs      // always populated, regardless of the logging toggle
response.RequestLog     // method/URL/status always; headers/body only if EnableLogging
response.ResponseLog
```

## Test Categorization (CI Filtering)

Tests in `Kibo.LegacyTests` carry xUnit `[Trait]` attributes so CI can run a fast subset on every push and reserve the rest for a nightly/full pipeline, via `dotnet test --filter`.

| Trait | Values | Meaning |
|---|---|---|
| `Category` | `Smoke` | Minimal, fast, critical-path checks (order creation succeeds, 404 on unknown order). |
| `Category` | `Regression` | Full behavioral coverage of the order lifecycle. |
| `Category` | `Security` | Injection/XSS-style payloads asserting the API treats them as opaque data. |
| `Category` | `EdgeCase` | Missing-validation / malformed-input findings (see `EDGE_CASE_FINDINGS.md`). |
| `Category` | `Performance` | Bounded large-payload/large-array probes checking for a performance cliff. |
| `Category` | `Observability` | Diagnostics: timing, correlation IDs, request/response logging toggle. |
| `Speed` | `Slow` | Tests with real wait time or bulk payloads (status-transition poll, 5,000-item array, 100KB field) — excluded from a fast gate. |

```bash
# Fast CI gate: smoke tests only
dotnet test --filter "Category=Smoke"

# Full suite minus slow tests
dotnet test --filter "Speed!=Slow"

# Everything security-related
dotnet test --filter "Category=Security"

# Combine: regression suite, excluding slow tests
dotnet test --filter "Category=Regression&Speed!=Slow"
```

A test can carry multiple `Category` traits (e.g. a class-level `EdgeCase` plus a method-level `Security`) — it matches a filter on either value.

## Design Non-Goals

- **No third-party faker library.** `RandomData` hand-rolls email/SKU/quantity/price generation — the randomness needed is simple enough that a dependency (e.g. Bogus) would be overkill.
- **No shared models with `Kibo.MockApi`.** DTOs are duplicated deliberately, not shared, to keep the framework decoupled from the API's internals.
- **No implicit retries.** `Poller` waits for a condition; it does not retry failed HTTP calls transparently — callers decide what "not ready yet" means for their scenario.

## See Also

- [tests/Kibo.LegacyTests/KiboApiClientFixture.cs](../../tests/Kibo.LegacyTests/KiboApiClientFixture.cs) — shared-client fixture pattern
- [tests/Kibo.LegacyTests/ObservabilityTests.cs](../../tests/Kibo.LegacyTests/ObservabilityTests.cs) — diagnostics/correlation ID/timing usage
- [tests/Kibo.LegacyTests/OrderEdgeCaseTests.cs](../../tests/Kibo.LegacyTests/OrderEdgeCaseTests.cs) — builder edge-case and `PostRawAsync` usage
