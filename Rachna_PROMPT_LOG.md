# AI Prompt Log — Rachna Dahiya

Kept live throughout the Kibo SDET Challenge (Tasks 1–6). Each entry documents
a significant AI interaction: the prompt, the tool, the task it served, and
what I kept / changed / rejected from the output.

---

## Prompt 1 — Task 1 (Platform Shift) — Codebase Analysis & Technical Spec

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** Asked Claude to explore the actual `OrderTests.cs` and
`Kibo.MockApi` source (not just the instructions doc), then draft a working
plan following the earlier-agreed roadmap, and produce a Technical
Specification Document covering the implementation and framework
architecture, referencing the real files.

**Outcome:**
- Claude read `Program.cs`, `OrdersController.cs`, `Order.cs`, `OrderStore.cs`,
  and `OrderTests.cs` directly instead of inferring behavior from the
  instructions doc alone. This surfaced two things the instructions didn't
  call out explicitly, which I confirmed against source before accepting:
  1. `OrderStore` is a static in-memory dictionary with **no reset endpoint**
     — the framework/tests can never assume a clean server state between runs.
  2. The API has **no server-side handling of any correlation-ID header** —
     so Task 6's correlation ID requirement is necessarily client-side/log-only,
     not something the server will echo back or validate.
- **Kept:** the full proposed architecture (namespace layout, `KiboApiClient`
  / `OrderBuilder` / `Poller` / `DiagnosticsHandler` class shapes, the
  legacy-test-to-new-test mapping table, the 5 edge-case scenarios).
- **Modified:** pushed back on any dependency on a third-party fake-data
  library (e.g. Bogus) for the `OrderBuilder` — asked for a hand-rolled
  `System.Random`-based approach instead, to avoid adding NuGet restore
  friction / external dependency risk in an interview environment. Claude's
  spec was updated to reflect this as a locked decision, with a note to
  revisit only if the hand-rolled randomness proves insufficient.
- **Rejected:** nothing yet at this stage — this was a planning artifact, not
  generated production code. Judgment calls on the actual generated C#
  implementation will be logged as later entries once code is written.

**File produced:** `TECHNICAL_SPEC.md` (repo root).

---

---

## Prompt 2 — Task 1 & Task 6 (Base Client Scaffold + Diagnostics)

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** "Proceed with Step 1 of the roadmap [scaffold
`KiboApiOptions`, `KiboApiClient`, `KiboApiResponse<T>`, `DiagnosticsHandler`],
and in the new generated code make sure to identify anti-patterns, scaffold
the base client class, and generate boilerplate" — directly invoking the
approach the candidate instructions suggest for Task 1 (💡 callout at
`CANDIDATE_INSTRUCTIONS.md:129`).

**Outcome:**
- Claude scaffolded 5 files: `Configuration/KiboApiOptions.cs`,
  `Models/Order.cs`, `Client/KiboApiResponse.cs`, `Client/DiagnosticsHandler.cs`,
  `Client/KiboApiClient.cs`, and deleted the now-obsolete `Placeholder.cs`.
- Asked for anti-patterns to be identified **in the generated code itself**
  (not just the spec) — Claude added XML doc comments on `KiboApiClient` and
  `KiboApiOptions` that cite the exact legacy line numbers each design
  decision eliminates (e.g. "new HttpClient() per test... was lines 24, 60,
  92, 143"). Kept this as-is — it's genuinely useful traceability for a
  reviewer checking the refactor claim against the original file, not filler.
- **Kept:** the `DiagnosticsHandler` design using `HttpRequestOptionsKey<T>`
  to smuggle timing/logging data from the `DelegatingHandler` back to
  `KiboApiClient` via `request.Options` — avoids static/shared mutable state
  across concurrent requests, which a naive first draft (a static
  dictionary keyed by correlation ID) would have gotten wrong under
  parallel test execution.
- **Changed:** the first draft used `JsonContent.Create(order)` from
  `System.Net.Http.Json`. I checked whether that namespace ships in-box for
  a plain `Microsoft.NET.Sdk` class library (vs. `Sdk.Web`) and wasn't
  confident it does without an extra `PackageReference`. Rather than add a
  new dependency to chase down, asked Claude to rewrite `CreateOrderAsync`
  using manual `JsonSerializer.Serialize` + `StringContent` instead — zero
  new packages, consistent with the "dependency-light" decision already
  locked in `TECHNICAL_SPEC.md` §8. Verified with `dotnet build`: 0
  warnings, 0 errors.
- **Changed:** an early version of `PostRawAsync` reused the generic
  `SendAsync<T>` with an awkward `(T)(object)rawBody!` cast to force `T =
  string` through the JSON-deserializing path — flagged this myself as
  fragile (a body that happens to be valid JSON containing e.g. `"error"`
  would get mis-deserialized as a JSON string literal and throw). Had it
  refactored into a shared `SendCoreAsync` returning the raw tuple, with
  `SendAsync<T>` and `PostRawAsync` each building their own typed response
  off of it — no casting, no accidental double-JSON-parsing.
- **Rejected:** nothing outright discarded from this round; the two
  "changed" items above were refinements, not rejections of the overall
  approach.

**Verification:** `dotnet build src/Kibo.TestingFramework/Kibo.TestingFramework.csproj`
→ Build succeeded, 0 warnings, 0 errors.

---

---

## Prompt 3 — Task 1 (Config) — appsettings.json / IOptions&lt;T&gt; attempt, reverted

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** Asked Claude to switch configuration to environment-specific
appsettings.json files (local/qa/prod) loaded via `IOptions<T>`, and to review
the rest of `Kibo.TestingFramework` for other defaults worth externalizing,
while avoiding any security-sensitive settings.

**Outcome — this one didn't survive review, and that's the point of logging it:**
- Claude's first move was to add `Microsoft.Extensions.Options` /
  `Configuration` / `Configuration.Json` / `Configuration.Binder` — the
  actual BCL packages `IOptions<T>` requires. I rejected that: I want
  `Kibo.TestingFramework` to stay a zero-dependency class library, and pulling
  in four packages for a config toggle felt disproportionate for this scope.
- Claude then offered a middle ground (hand-roll an `IOptions<T>`-shaped
  interface + a manual `System.Text.Json` file loader, no new packages) via
  `AskUserQuestion` rather than just picking one silently — asked me to
  confirm before writing more code, which I appreciated since it's a real
  fork in the design, not a detail.
- On reflection, even the hand-rolled version added a new loader class,
  4 new JSON files, and cross-project file-linking just to parameterize 3
  values (`BaseUrl`, `EnableLogging`, `DefaultTenantId`) that the existing
  `KiboApiOptions` env-var mechanism from Step 1 already handles adequately
  for this challenge's actual scope (one mock API, no real multi-environment
  deployment). Decided this was solving a problem the project doesn't have
  yet — **rejected the whole direction** and had Claude revert it.
- **Verification of the revert itself:** confirmed via `git status` that the
  working tree matched the pre-attempt state exactly (only the Step 1 SDK
  files + this log + the spec remained as diffs vs. `HEAD`), and re-ran
  `dotnet build` on the full solution — 0 warnings, 0 errors.
- **Takeaway kept for later:** if a real multi-environment need shows up
  (e.g. Task 4/6 needing a genuinely different QA endpoint), revisit with a
  narrower, single-purpose solution rather than a general config-layering
  system — YAGNI held up as the right call here.

---

---

## Prompt 4 — Task 2 (Fluent Data Builder)

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** "Proceed with step 2 of the roadmap" — build
`OrderBuilder`/`LineItemBuilder` per the interface already sketched in
`TECHNICAL_SPEC.md` §4.

**Outcome:**
- Claude scaffolded `Builders/RandomData.cs`, `Builders/LineItemBuilder.cs`,
  `Builders/OrderBuilder.cs`, consistent with the earlier locked decision to
  hand-roll randomness via `Random.Shared` instead of a faker package.
- **Kept:** the overall builder shape from the spec — `WithCustomerEmail`,
  `ForTenant`, `WithItems(n)`, `WithItem(...)`, `Build()`.
- **Judgment call I verified rather than assumed:** the spec didn't pin down
  whether `WithItem(...)` after `WithItems(n)` should *add* a line item or
  *replace* the set. Claude picked "additive" and documented it in an XML
  comment. Rather than take that on faith, I had it write a throwaway xUnit
  smoke test exercising exactly that chain
  (`WithItems(2).WithItem(li => ...)` → asserts 3 items) plus zero-config
  validity, `WithItems(0)` → empty cart, explicit overrides, and that calling
  `.Build()` twice on the same builder instance doesn't alias the same
  `List<LineItem>` (mutating one built order's line items must not leak into
  a second `Build()` call). All 6 assertions passed on the first run — ran
  `dotnet test --filter _OrderBuilderSmokeTest`, confirmed, then deleted the
  temp file (kept the `ProjectReference` it needed, since that's real
  infrastructure the refactor step will need anyway).
- **Rejected:** nothing from this round — the design held up under the
  smoke test, so no rework was needed.

**Verification:** `dotnet test --filter FullyQualifiedName~_OrderBuilderSmokeTest`
→ 6/6 passed (temp test since removed); `dotnet build` on full solution →
0 warnings, 0 errors.

---

---

## Prompt 5 — Task 3 (Resiliency & Polling)

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** "Proceed with Step 3" — build `Poller.WaitUntilAsync`
against 5 explicit requirements I restated: configurable interval (default
500ms), configurable timeout (default 15s), a clear timeout exception
including last-observed state, return-as-soon-as-satisfied (no unnecessary
waiting), and full genericity (not order-specific).

**Outcome:**
- Claude scaffolded `Polling/Poller.cs` and `Polling/PollingTimeoutException.cs`.
  First draft included a `hasObserved` bool flag to guard a "no successful
  poll completed" branch in the timeout message. I pointed out that branch
  was dead code — the loop always assigns `lastObserved` before it can ever
  reach the timeout-throw path, so that state is unreachable. Claude removed
  the flag and simplified the loop, which I could verify directly by reading
  the control flow (assignment happens unconditionally before either the
  condition-check or the timeout-check).
- **Kept:** the "check first, delay second" loop structure — it's what
  actually satisfies "returns as soon as the condition is met," and the
  `Describe<T>` fallback (JSON-serialize, falling back to `ToString()` if a
  type isn't serializable) so the exception message stays useful for
  arbitrary `T`, not just `Order`.
- **Verification — didn't take "requirements met" on description alone:**
  wrote a throwaway xUnit suite covering all 5 requirements with real timing
  assertions (immediate-return case < 200ms, a 3-poll case bounded well
  under its timeout, a forced-timeout case asserting both the exception
  message content and that multiple polls actually happened, the
  default-parameter overload, and a `string`-typed poll proving it isn't
  Order-specific) — 5/5 passed, then deleted.
- **Then went further and validated against the real trap this task exists
  for:** started `Kibo.MockApi` for real, wrote a second throwaway test that
  creates an order via `OrderBuilder`, calls `KiboApiClient`, and polls with
  `Poller.WaitUntilAsync` for the actual `"ReadyForFulfillment"` transition
  — asserted the elapsed time landed between 4.5s and 6s (i.e. close to the
  server's real 5s flip, not the old 6s `Thread.Sleep` ceiling and not a
  false-positive near-instant return). Passed in 5s. Deleted the test after,
  then stopped the orphaned `Kibo.MockApi` background process (`Stop-Process`
  via PowerShell after `TaskStop` couldn't find it — the wrapper script had
  already reported "completed" even though the `dotnet run &` child was
  still alive) so nothing was left running.
- **Rejected:** nothing beyond the dead-code branch above.

**Verification:** synthetic suite 5/5 passed; real end-to-end poll against
the live Mock API passed in ~5s; `dotnet build` on full solution → 0
warnings, 0 errors; confirmed no orphaned `Kibo.MockApi` process left
listening on port 5000 afterward.

---

---

## Prompt 6 — Task 1 completion (Refactor OrderTests.cs)

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** "Proceed with Step 4 — refactor OrderTests.cs onto the
client/builder/poller built in Steps 1–3, confirm parity with the legacy
baseline (4 passing, no more Thread.Sleep)."

**Outcome:**
- Claude added `KiboApiClientFixture` (`IClassFixture<T>`, one shared
  `KiboApiClient`/`HttpClient` per test class) and rewrote all 4 tests onto
  `OrderBuilder` + `KiboApiClient` + `Poller.WaitUntilAsync`.
- **Judgment call worth recording:** the original `CreateOrder_WithoutTenantHeader_Returns401`
  test needs to send a request with NO tenant header, but `OrderBuilder`
  always sets a default tenant ("tenant-default") and `CreateOrderAsync`
  prefers that over the client's own default. Instead of reaching for the
  `PostRawAsync` escape hatch (which would've meant hand-writing JSON again —
  reintroducing the exact anti-pattern being removed), used the existing
  `tenantOverride: ""` parameter: empty string fails the
  `IsNullOrWhiteSpace` check inside `CreateOrderAsync`, so the header is
  skipped entirely while the rest of the call stays fully typed. Confirmed
  this was intentional design from Step 1, not a workaround — the parameter
  was already built for exactly this case, just hadn't been exercised yet.
- **Kept:** the whole refactor as generated — no rework needed this round.
- **Rejected:** nothing.

**Verification:** started `Kibo.MockApi` for real, ran
`dotnet test tests/Kibo.LegacyTests` → **4/4 passed in 5s total** (vs. the
legacy suite's fixed 6s+ `Thread.Sleep`), confirmed via `grep` that no
`Thread.Sleep` call remains anywhere in the test project (only two comments
mention it, documenting what was removed), `dotnet build` on the full
solution → 0 warnings/errors, then stopped the Mock API process so nothing
was left running.

---

---

## Prompt 7 — Task 4 (AI-Driven Edge Cases, expanded to security/destructive/XSS/DoS)

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** "Proceed with Step 5" plus an explicit ask to go beyond
the instructions' baseline 5 scenarios and add security tests, destructive
tests, and XSS/DoS vectors specifically.

**Outcome:**
- Claude generated 10 test methods (12 executed cases via a 3-case `[Theory]`
  for pricing/quantity) in a new `OrderEdgeCaseTests.cs`: SQL-injection-style
  strings in both the tenant header and a body field (`ProductCode`), an XSS
  payload in `CustomerEmail`, negative price / zero / negative quantity,
  empty `lineItems`, a `customerEmail` field omitted entirely from raw JSON,
  deliberately malformed (unparseable) JSON syntax, an oversized email field
  (100k chars), a 5,000-item line-items array, and a Unicode/emoji/RTL-script
  email round-trip.
- **Pushed back on how "DoS vector" should be interpreted:** a literal
  flood/volumetric test (many concurrent requests trying to actually degrade
  the service) would cross from "edge-case coverage" into something I didn't
  want run against even a local sandboxed API without more thought. Redirected
  to a single bounded large-payload probe per case (100k-char field, 5,000-item
  array) that checks for a performance cliff via `response.ElapsedMs` — enough
  to reveal that the API has *no* size limits at all (the actual finding worth
  reporting) without doing anything resembling an actual attack. Documented
  this scope boundary directly in the file's class-level XML doc so a reviewer
  doesn't misread the intent.
- **On the XSS test specifically:** had Claude be precise in the comment about
  what "OK" actually means here — a JSON API returning a payload verbatim in a
  JSON field isn't itself an XSS vulnerability (no HTML is being rendered);
  the real risk is downstream, in whatever UI might later render
  `customerEmail` unescaped. Wanted that nuance on record rather than a
  blanket "no XSS found," which would overstate what was actually verified.
- **Kept:** the `// BUG:` / `// OK:` comment convention per finding, exactly
  as required by Task 4's "document expected vs. actual" instruction —
  6 BUG findings (no validation on price/quantity/empty-cart/missing-field/
  oversized-field/oversized-array) and 4 OK findings (SQLi-safe by virtue of
  no DB, malformed JSON correctly 400s, Unicode round-trips cleanly, and the
  qualified XSS note above).
- **Rejected:** nothing outright — the redirect on DoS scope above was a
  refinement mid-generation, not a rejection of a finished artifact.

**Verification:** started `Kibo.MockApi` for real, ran
`dotnet test --filter FullyQualifiedName~OrderEdgeCaseTests` → **12/12
passed** in 612ms, then the full test project (`OrderTests` +
`OrderEdgeCaseTests`) → **16/16 passed** in 5s (no regression to the Step 4
refactor), `dotnet build` on the full solution → 0 warnings/errors, Mock API
process stopped afterward.

---

---

## Prompt 8 — Task 6 completion (Observability demonstration tests)

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** "Proceed with Step 6" — the observability plumbing
(`DiagnosticsHandler`, `KiboApiResponse<T>.ElapsedMs`/`CorrelationId`/
`RequestLog`/`ResponseLog`) was already built in Step 1; this step just
needed the dedicated demonstration tests Task 6 explicitly requires
("write at least 1 test that asserts on response time").

**Outcome:**
- Claude added `ObservabilityTests.cs` with 5 tests: the required timing
  assertion (`ElapsedMs < 500ms` on order creation), proof that timing +
  correlation ID are populated even on a "failing" response (404, not just
  the happy path), proof that two requests get distinct correlation IDs, and
  a pair of tests proving the logging toggle actually gates body content
  (off by default → `RequestLog`/`ResponseLog` omit the email; explicitly
  enabled → they include it).
- **Kept:** using dedicated `KiboApiClient` instances (not the shared class
  fixture) for the two logging-toggle tests, with the reasoning documented
  inline — those two need an unambiguous, explicit `enableLogging` value
  per test regardless of any ambient `KIBO_TEST_LOGGING` env var, which the
  shared fixture's default-constructed client can't guarantee.
- **Rejected:** nothing — this step was mostly making already-built Step 1
  behavior demonstrable/assertable rather than new design surface, so there
  wasn't much to push back on.

**Verification:** started `Kibo.MockApi` for real, ran
`dotnet test --filter FullyQualifiedName~ObservabilityTests` → **5/5
passed** in 480ms, then the full test project (`OrderTests` +
`OrderEdgeCaseTests` + `ObservabilityTests`) → **21/21 passed** in 5s (no
regressions across any prior step), `dotnet build` on the full solution →
0 warnings/errors, Mock API process stopped afterward.

**All 6 candidate tasks are now implemented.** Final wrap-up (full-solution
build/test pass, warnings review) still to come.

---

---

## Prompt 9 — Task 4 (Standalone findings document)

**Tool:** Claude Code (Sonnet 5)

**Prompt (summary):** "Generate a new document summary of findings at root
level" documenting expected vs. actual behavior for the Task 4 edge cases —
i.e. surface the `// BUG:`/`// OK:` comments already in
`OrderEdgeCaseTests.cs` as a standalone, reviewer-readable document rather
than something only visible by reading test code.

**Outcome:**
- Claude re-read the actual current `OrderEdgeCaseTests.cs` (not a
  recollection of what it wrote earlier) to make sure the findings document
  matches the real, currently-committed test assertions exactly — important
  since this file becomes a bug report and it needs to be accurate, not
  approximately right.
- Produced `EDGE_CASE_FINDINGS.md`: a results table (6 BUG / 6 OK across 12
  cases), a "detail" section unpacking the two nuanced "OK, with a caveat"
  findings (XSS risk being downstream-consumer-scoped, SQLi tests being
  regression guards rather than active vulnerabilities), and a prioritized
  recommendations section (validation attributes first since it closes 5 of
  6 bugs at the same root cause; size caps second; no action needed on the
  rest).
- **Kept:** the full table as generated — cross-checked each row's
  Expected/Actual/Verdict against the actual test file line-by-line rather
  than skimming, since a findings doc that misrepresents its own evidence
  would be worse than not having one.
- **Rejected:** nothing — this was a straightforward "extract and present"
  task once the underlying test evidence already existed from Step 5.

---

*(Task 5 target of 5+ entries spanning multiple tasks — met, now at 9,
covering Tasks 1, 2, 3, 4, and 6.)*
