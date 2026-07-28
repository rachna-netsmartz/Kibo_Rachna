# Task 4 — Edge Case & Security Findings

Summary of expected-vs-actual behavior for every destructive/edge-case test in
[`tests/Kibo.LegacyTests/OrderEdgeCaseTests.cs`](tests/Kibo.LegacyTests/OrderEdgeCaseTests.cs).
The `// BUG:` / `// OK:` comments in that file are the source of truth; this
document is a readable rollup of the same findings for anyone reviewing
results without reading test code, per the candidate instructions' Task 4
requirement to "document the expected vs. actual behavior" and flag poorly
handled edge cases as a bug report.

All 12 cases were run against a real, running `Kibo.MockApi` instance — none
of this is speculative. **12/12 assertions passed**, because each test
asserts the API's actual observed behavior (bug or not); a `BUG` verdict
below means "the API currently accepts input a real fulfillment service
should reject," not that the test itself failed.

**Scope note:** the two oversized-payload cases send a single bounded
request (a 100KB field, a 5,000-item array) to a locally-running instance we
own, to check for a performance cliff or crash — not a flood/volumetric
attack. That's the appropriate boundary for authorized testing of your own
local sandbox.

## Result summary

| Verdict | Count |
|---|---|
| 🐛 BUG (missing validation / unbounded input) | 6 |
| ✅ OK (behaves correctly, or risk correctly scoped elsewhere) | 6 |
| **Total cases** | **12** |

## Findings

| # | Category | Test | Input | Expected | Actual | Verdict |
|---|---|---|---|---|---|---|
| 1 | Injection | `SqlInjectionAttempt_InTenantHeader_IsTreatedAsOpaqueString` | `' OR '1'='1'; DROP TABLE Orders; --` as `x-kibo-tenant` | Treated as an opaque string, no error | `201 Created`; value stored verbatim in `TenantId`, no query/command execution | ✅ OK |
| 2 | Injection | `SqlInjectionAttempt_InProductCode_IsTreatedAsOpaqueString` | `SKU-1'; DROP TABLE Orders; --` as `productCode` | Treated as an opaque string, no error | `201 Created`; value stored verbatim | ✅ OK |
| 3 | XSS | `XssPayload_InCustomerEmail_IsStoredAndReturnedAsPlainData` | `<script>alert('xss')</script>@example.com` as `customerEmail` | No server error; payload returned as inert JSON data | `201 Created`; payload round-tripped unmodified in the JSON body | ✅ OK — see caveat below |
| 4 | Business validation | `LineItem_WithInvalidPricingOrQuantity_IsAcceptedWithoutValidation` | `unitPrice = -10.00` | `400 Bad Request` | `201 Created`; negative price persisted | 🐛 BUG |
| 5 | Business validation | same test, `quantity = 0` | `400 Bad Request` | `201 Created`; zero quantity persisted | 🐛 BUG |
| 6 | Business validation | same test, `unitPrice = -5.00, quantity = -3` | `400 Bad Request` | `201 Created`; both negative values persisted | 🐛 BUG |
| 7 | Business validation | `EmptyLineItemsArray_IsAcceptedWithoutValidation` | `lineItems: []` | `400 Bad Request` (an order with nothing to fulfill is invalid) | `201 Created`; empty cart order created | 🐛 BUG |
| 8 | Required-field validation | `MissingCustomerEmailField_IsAcceptedWithoutValidation` | JSON body with `customerEmail` key omitted entirely | `400 Bad Request` | `201 Created`; `customerEmail` silently defaults to `""` | 🐛 BUG |
| 9 | Malformed input | `MalformedJsonSyntax_ReturnsClientErrorNotServerError` | Syntactically broken/unterminated JSON | `400 Bad Request`, not a `500` | `400 Bad Request` — ASP.NET Core's model binder rejects it before the controller runs | ✅ OK |
| 10 | Oversized field / DoS-adjacent | `ExtremelyLongCustomerEmail_DoesNotDegradeOrCrash` | 100,000-character `customerEmail` | Either rejected (`400`, length cap) or accepted with no perf impact | `201 Created` in well under 5s — but **no length cap exists at all**; only tested up to 100KB | 🐛 BUG |
| 11 | Oversized collection / DoS-adjacent | `LargeLineItemsArray_DoesNotDegradeOrCrash` | 5,000-item `lineItems` array | Either rejected (`400`, size cap) or accepted with no perf impact | `201 Created` in well under 5s — but **no array-size cap exists at all**; only tested up to 5,000 items | 🐛 BUG |
| 12 | Unicode / i18n | `UnicodeAndSpecialCharacters_InCustomerEmail_RoundTripCorrectly` | Accented characters, emoji, Arabic (RTL) script in `customerEmail` | Round-trips unmodified | `201 Created`; value round-tripped byte-for-byte correct | ✅ OK |

## Detail on the two "OK, with a caveat" findings

- **#3 (XSS in `customerEmail`):** Returning the payload verbatim in a JSON
  response is not itself an XSS vulnerability — no HTML is being rendered by
  this API. The real risk is one layer downstream: if any future consumer
  (an admin dashboard, an order-confirmation email template, a support
  tool) renders `customerEmail` into HTML without escaping it, *that*
  surface would be exploitable. `Kibo.MockApi` performs no output
  sanitization to catch that for a careless consumer, so this is worth
  flagging to whoever builds the next layer, even though it's not a defect
  in this API itself.
- **#1/#2 (SQL injection attempts):** Not exploitable today because
  `OrderStore` is an in-memory `ConcurrentDictionary` — there is no database
  or query string being constructed. These two tests exist as **regression
  guards**: if `TenantId` or `ProductCode` are ever used to build a
  query/command string in a future real-database-backed version of this
  service, an unescaped value like `' OR '1'='1'; DROP TABLE Orders; --`
  must still be treated as inert data, not executable syntax.

## Recommendations (in priority order)

1. **Add model validation** (`[Required]` on `CustomerEmail`, a custom
   validator or `[Range]`-style check rejecting `Quantity <= 0` /
   `UnitPrice < 0`, and a minimum-length check on `LineItems`) — closes
   findings #4–8 in one pass, since they're all the same root cause: the
   `Order`/`LineItem` models carry no validation attributes and the
   controller does no manual checking before persisting.
2. **Add reasonable upper bounds** on `CustomerEmail` length and
   `LineItems` count (and consider a Kestrel/ASP.NET Core max-request-body-size
   setting as defense in depth) — closes #10–11. Neither is an active
   exploit today, but "no limit at all" is the underlying gap worth fixing
   before this API sees untrusted traffic.
3. **No action required** for #1–3, #9, #12 — current behavior is correct
   or appropriately scoped; #1–3 are already covered by regression tests
   that would catch a future regression if that ever changed.
