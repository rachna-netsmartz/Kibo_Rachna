# Kibo Testing Platform — Technical Specification

Author: Rachna Dahiya
Status: **Implemented** — all 6 tasks complete, 21/21 tests passing, 0 build warnings.
See `Rachna_PROMPT_LOG.md` for the build log and design decisions made (and
reverted) along the way; §9's roadmap below reflects what actually shipped.

---

## 1. Purpose & Scope

Design and build `Kibo.TestingFramework`, a reusable SDK, and refactor
`Kibo.LegacyTests/OrderTests.cs` onto it, per `CANDIDATE_INSTRUCTIONS.md`
Tasks 1–6. This document is the implementation blueprint: it locks in the
architecture before code is written so the build phase is mechanical.

---

## 2. System Under Test — `Kibo.MockApi` (read-only, confirmed by source)

| File | Role |
|---|---|
| `Program.cs` | Kestrel forced to `http://localhost:5000`. No config-driven base URL — **tests must not assume this is the only valid environment**, but the server itself is hardcoded. |
| `Controllers/OrdersController.cs` | `POST /v1/orders`, `GET /v1/orders/{id}` |
| `Models/Order.cs` | `Order { Id, TenantId, CustomerEmail, Status, LineItems[] }`, `LineItem { ProductCode, Quantity, UnitPrice }` |
| `Storage/OrderStore.cs` | Static in-memory `ConcurrentDictionary`. Has an internal `Clear()` **not exposed via any endpoint** — the framework cannot reset server state between runs; tests must be written to tolerate accumulated state (never assume an empty store). |

### Confirmed behavioral contract
- `POST /v1/orders` → `401` if `x-kibo-tenant` header missing/blank (checked via `Request.Headers.TryGetValue`, whitespace-trimmed).
- On success → `201 Created`, body has generated `Id` (Guid), `TenantId` = header value, `Status = "Pending"`.
- Fire-and-forget `Task.Run` flips status to `"ReadyForFulfillment"` **exactly 5.0s** after creation (`Controllers/OrdersController.cs:36-40`) — this is the deliberate polling trap.
- `GET /v1/orders/{id}` → `200` + order body, or `404` with `{ error }` payload.
- No endpoint reads or reflects a correlation-id header — any correlation ID we add (Task 6) is **client-side only**, for our own log correlation, not a server contract.
- `Order.Id` is `[FromBody]`-bound but overwritten server-side (`order.Id = Guid.NewGuid()`), so a builder never needs to set it.

---

## 3. Legacy Test Analysis — `tests/Kibo.LegacyTests/OrderTests.cs`

4 tests, all confirmed to share the same defects (the file's own header comment
is accurate; verified line-by-line):

| Anti-pattern | Occurrences |
|---|---|
| `new HttpClient()` per test, never disposed | Lines 24, 60, 92, 143 (4×) |
| Hardcoded `http://localhost:5000` | Lines 27, 63, 95, 146 (4×) |
| `x-kibo-tenant` header duplicated | Lines 30, 98, 149 (3×; test 2 intentionally omits it) |
| Inline raw JSON string literals | Lines 33-44, 68-79, 101-112 (3×) |
| `Thread.Sleep(6000)` instead of polling | Line 130 — always burns 6s even though the transition happens at 5.0s |
| No setup/teardown, no shared config | Whole file |

Test-by-test intent (to preserve behavior during refactor):
1. `CreateOrder_ReturnsSuccess` — 201 + body contains `"Pending"`.
2. `CreateOrder_WithoutTenantHeader_Returns401` — 401 when header omitted.
3. `GetOrder_AfterCreation_StatusBecomesReadyForFulfillment` — create, wait for transition, GET returns `"ReadyForFulfillment"`. **Sleep → Poller.WaitUntilAsync swap goes here.**
4. `GetOrder_WithInvalidId_Returns404` — random Guid → 404.

---

## 4. Target Architecture — `Kibo.TestingFramework`

```
Kibo.TestingFramework/
├── Configuration/
│   └── KiboApiOptions.cs         // BaseUrl, EnableLogging — env var > ctor arg > default
├── Client/
│   ├── KiboApiClient.cs          // owns HttpClient, exposes CreateOrderAsync/GetOrderAsync
│   ├── KiboApiResponse.cs        // T Data, HttpStatusCode, long ElapsedMs, string RequestLog/ResponseLog, string CorrelationId
│   └── DiagnosticsHandler.cs     // DelegatingHandler: timing (always on) + request/response logging (toggle)
├── Builders/
│   ├── OrderBuilder.cs           // fluent, sensible defaults, .Build()
│   └── LineItemBuilder.cs        // fluent, used internally by OrderBuilder.WithItems(n)
├── Polling/
│   ├── Poller.cs                 // static WaitUntilAsync<T>(...)
│   └── PollingTimeoutException.cs
└── Models/
    └── Order.cs, LineItem.cs     // local DTOs mirroring MockApi.Models (framework must not reference MockApi project directly — tests are a black-box client)
```

Design decisions locked in:
- **No dependency on `Kibo.MockApi` project.** The framework talks to the API only over HTTP, so it needs its own `Order`/`LineItem` DTOs (mirrors, not shared types) — this is what makes the SDK realistic/reusable against a real deployed service, not just this in-proc mock.
- **Base URL resolution order:** `KIBO_API_BASE_URL` env var → constructor parameter → default `http://localhost:5000`. Satisfies "configurable" requirement without over-engineering a config-file loader nobody asked for.
- **HttpClient lifecycle:** one `HttpClient` per `KiboApiClient` instance (test collection fixture, not per-test), `DiagnosticsHandler` as the `HttpMessageHandler`, disposed via `IDisposable`/`IAsyncLifetime` in the xUnit fixture.
- **Randomization for `OrderBuilder`:** hand-rolled via `System.Random`/`Guid`, no third-party data-faker package — keeps `dotnet restore` dependency-free for an interview environment where NuGet access is a variable I don't want to gate the build on. Revisit only if the hand-rolled version feels insufficient.
- **Correlation ID:** `KiboApiClient` generates one `Guid` per client instance (or accepts an override), attaches it as `x-correlation-id` on every outgoing request purely for log correlation — documented in the spec as client-side-only since the API doesn't consume it.
- **Logging toggle:** off by default; enabled via `KIBO_TEST_LOGGING=true` env var or `new KiboApiClient(enableLogging: true)`. Timing capture is unconditional (cheap, per requirements).

### `KiboApiClient` surface (final API shape)
```csharp
public sealed class KiboApiClient : IDisposable
{
    public KiboApiClient(string? baseUrl = null, bool? enableLogging = null, string? tenantId = null);

    public Task<KiboApiResponse<Order>> CreateOrderAsync(Order order, string? tenantOverride = null, CancellationToken ct = default);
    public Task<KiboApiResponse<Order>> GetOrderAsync(Guid orderId, CancellationToken ct = default);
    // Raw variants for edge-case tests that must send malformed payloads / omit headers:
    public Task<KiboApiResponse<string>> PostRawAsync(string path, string rawJson, IDictionary<string,string>? headers = null, CancellationToken ct = default);
}
```
The `PostRawAsync` escape hatch exists specifically for Task 4 (SQLi-style header injection, malformed JSON, missing fields) where a strongly-typed `Order` can't represent the invalid input under test.

### `OrderBuilder` surface
```csharp
var order = new OrderBuilder()
    .WithCustomerEmail("test@kibo.com")
    .WithItems(2)
    .WithItem(li => li.WithProductCode("SKU-999").WithQuantity(0))
    .ForTenant("tenant-xyz")
    .Build();
```
Zero-arg `new OrderBuilder().Build()` produces a fully valid order (random email, 1 random line item, tenant `"tenant-default"`).

### `Poller` surface
```csharp
public static class Poller
{
    public static Task<T> WaitUntilAsync<T>(
        Func<Task<T>> action,
        Func<T, bool> condition,
        TimeSpan? interval = null,   // default 500ms
        TimeSpan? timeout = null,    // default 15s
        CancellationToken ct = default);
}
```
Throws `PollingTimeoutException` including the last observed `T` (via `ToString()`/serialized) and elapsed time on timeout. Loop checks condition immediately before first delay (avoids a wasted interval when the condition is already true).

### `KiboApiResponse<T>`
```csharp
public sealed class KiboApiResponse<T>
{
    public T? Data { get; init; }
    public HttpStatusCode StatusCode { get; init; }
    public long ElapsedMs { get; init; }
    public string RequestLog { get; init; }
    public string ResponseLog { get; init; }
    public string CorrelationId { get; init; }
}
```

---

## 5. Legacy Test → Framework Refactor Map

| Legacy test | New implementation |
|---|---|
| `CreateOrder_ReturnsSuccess` | `client.CreateOrderAsync(new OrderBuilder().Build())` → assert `201` + `Data.Status == "Pending"` |
| `CreateOrder_WithoutTenantHeader_Returns401` | Use `PostRawAsync` (or a client constructed/overridden with no tenant) → assert `401` |
| `GetOrder_AfterCreation_StatusBecomesReadyForFulfillment` | Create via builder, then `Poller.WaitUntilAsync(() => client.GetOrderAsync(id), r => r.Data.Status == "ReadyForFulfillment")` |
| `GetOrder_WithInvalidId_Returns404` | `client.GetOrderAsync(Guid.NewGuid())` → assert `404` |

All four move into an xUnit class fixture that owns one `KiboApiClient` for the class (IClassFixture / ICollectionFixture), eliminating per-test client construction.

---

## 6. Task 4 — Edge Case Test Plan (5 scenarios, AI-assisted generation to be logged in prompt log)

| # | Scenario | Endpoint | Expected | Tests for |
|---|---|---|---|---|
| 1 | SQL-injection-style string (`' OR '1'='1`) in `x-kibo-tenant` | POST | Treated as opaque string, order created with that literal `TenantId`, no 500 | Header value isn't parsed/executed — MockApi has no DB so this is a coverage/documentation case, not an exploitable one |
| 2 | Negative `unitPrice` / zero `quantity` line item | POST | No validation on the model → likely `201` with negative price accepted (bug candidate) | Missing business-rule validation |
| 3 | Extremely long `customerEmail` (10k+ chars) | POST | Likely `201` (no length cap) — document as a bug/finding | Missing input-length validation |
| 4 | Empty `lineItems: []` | POST | Likely `201` with zero items — order with no items is arguably invalid, document as bug | Missing required-collection validation |
| 5 | Missing required field (`customerEmail` omitted from JSON) entirely | POST | `CustomerEmail` defaults to `""` (model default), likely still `201` — document as bug (should probably 400) | Model binding doesn't enforce required fields |

Each test implemented with `KiboApiClient`/`OrderBuilder`/`PostRawAsync` as appropriate; each includes a `// BUG:` comment where the API's actual behavior diverges from what a real fulfillment system should enforce.

---

## 7. Task 6 — Observability Plan

- `DiagnosticsHandler : DelegatingHandler` wraps every call: starts a `Stopwatch`, captures method/URL/headers/body pre-send, captures status/headers/body post-receive, stamps `ElapsedMs` + `RequestLog`/`ResponseLog` onto the `KiboApiResponse<T>`.
- Logging body capture only executes when enabled (avoid buffering overhead by default); timing always recorded.
- Demonstration test: `CreateOrder_RespondsWithinExpectedTime` asserting `response.ElapsedMs < 500`.

---

## 8. Package / Project Changes Needed

- `Kibo.TestingFramework.csproj`: add `System.Net.Http.Json` (JSON extension helpers) — confirm during build whether net10 shared framework already includes it; add explicitly if `dotnet build` fails to resolve it.
- `Kibo.LegacyTests.csproj`: add project reference to `Kibo.TestingFramework` (per README's suggested `dotnet add reference` command).
- No new external NuGet dependencies beyond the above — deliberately avoiding Bogus/AutoFixture/RestSharp to keep the SDK dependency-light and the build reliable offline.

---

## 9. Execution Roadmap (sequencing — each step unblocks the next)

1. **Scaffold** `KiboApiOptions` + `KiboApiClient` + `KiboApiResponse<T>` + `DiagnosticsHandler` (Tasks 1 & 6 land together since the client needs the handler from the start, not bolted on later).
2. **Builders** — `OrderBuilder` / `LineItemBuilder` (Task 2).
3. **Poller** — `Poller.WaitUntilAsync` + `PollingTimeoutException` (Task 3).
4. **Refactor** `OrderTests.cs` onto the above four (Task 1 completion) — run `dotnet test` to confirm parity with legacy baseline (4 passing, no more `Thread.Sleep`).
5. **Edge-case tests** — new `OrderEdgeCaseTests.cs` implementing the 5 scenarios from §6 (Task 4).
6. **Timing assertion test** added to observability suite (Task 6 completion).
7. **`Rachna_PROMPT_LOG.md`** kept current throughout (Task 5) — already has entry #1 (this spec).
8. **Final pass** — `dotnet build`, `dotnet test`, warnings review, README/XML doc pass.

---

## 10. Open Design Decisions / Risks

- **Correlation ID header name** (`x-correlation-id`) is an assumption — API doesn't require or validate a specific name; safe to pick since it's outbound-only.
- **`OrderStore` never resets** between test runs within a process — edge-case tests must not assert on total order counts, only on the specific order(s) they created.
- **Hand-rolled randomization vs. a faker library** — revisit if `OrderBuilder`'s randomness needs grow (e.g., locale-aware emails); not needed for this scope.
- **`net10.0` availability** — spec assumes the installed SDK matches `Kibo.MockApi.csproj`'s `TargetFramework`; will surface immediately as a build error if not, not something to design around.
