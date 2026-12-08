# REFACTOR_NOTES — `POST /api/orders`

Code reviewed: [`legacy/OrderController.cs`](legacy/OrderController.cs) (the untouched AI-generated original; the
prompt that produced it is in [`docs/INITIAL_PROMPT.md`](docs/INITIAL_PROMPT.md)). Line numbers below refer to that file.

These notes were written **before** any refactoring. Each entry says what the smell is, what it costs us
in practice, and what the fix will be. Items marked **BUG** are confirmed defects with runtime evidence in
[`docs/evidence/`](docs/evidence/); the rest are design problems (risks that make bugs likely, slow, or hard to find).

## Summary table

| #  | Smell | Type | Lines | Severity |
|----|-------|------|-------|----------|
| 1  | Off-by-one stock check rejects an order for exactly the available stock | **BUG** | 111, 173 | High |
| 2  | Null dereference when the product does not exist (HTTP 500 + stack trace) | **BUG** | 110–111, 172–173, 205–206, 212–214 | High |
| 3  | Discount not applied at exactly 5,000 (`>` instead of `>=`) | **BUG** | 144, 221 | Medium |
| 4  | Same product on several lines is never summed → overselling, hidden by clamping stock to 0 | **BUG** | 100–141, 203–219 | High |
| 5  | Four empty `catch { }` blocks swallow every exception | Reliability | 26, 93, 239, 257 | High |
| 6  | No transaction: 2 + N + N `SaveChanges()` calls per order; partial writes possible | Data integrity | 207, 216, 237, 245 | High |
| 7  | Synchronous EF Core calls inside an `async` method; no `CancellationToken` | Performance | 91, 110, 159, 172, 205, 207, 212, 237, 245 | Medium |
| 8  | N+1 queries: the same product is loaded up to 4 times per line, in loops | Performance | 110, 172, 205, 212 | Medium |
| 9  | Order number built from `Orders.ToList().Count` | Perf + correctness | 159 | Medium |
| 10 | God method: HTTP, validation, pricing, persistence, logging in one ~270-line method | Design | 19–289 | High |
| 11 | Returns `Task<object>` + anonymous types; status set by mutating `HttpContext` | API design | 19, 28–31, 262–276 | Medium |
| 12 | Duplicated validation and pricing (a "preview" pass and a "real" pass) | Maintainability | 34–86 vs 100–141; 143–149 vs 220–227 | Medium |
| 13 | Magic numbers for business rules | Maintainability | 46, 82, 108, 144, 146, 148, 151, 159, 221, 223, 226 | Low |
| 14 | Deeply nested `if/else` (arrow code, 7 levels) | Readability | 95–288 | Low |
| 15 | No structured logging: `Console.WriteLine` + hand-rolled `orders.log` file | Observability | 248–259 | Medium |
| 16 | `DbContext` injected straight into the "controller"; nothing is unit-testable | Testability | 7–12 | Medium |
| 17 | Rounding each amount separately after computing the total | Correctness (money) | 227–233 | Low |
| 18 | Zero automated tests | Process | — | High |

18 distinct smells (the assignment asks for 10+).

---

## Confirmed bugs

### 1. Off-by-one in the stock check — **BUG**
- **Where:** `if (p.Stock <= line.Quantity)` (line 111) and again `if (product.Stock <= item.Quantity)` (line 173).
- **Consequence:** A customer ordering exactly the remaining units (e.g. the last 5 USB-C docks) gets
  `409 Insufficient stock`. The last unit of every product can never be sold. This is lost revenue that
  looks like a stock problem, so it would be reported to the warehouse team, not to developers.
- **Evidence:** the new integration test, run against the original code, fails with
  `Expected 201 Created but got 409. Body: {"error":"Insufficient stock for USB-C Dock"}`
  ([`01-integration-test-on-original.txt`](docs/evidence/01-integration-test-on-original.txt)).
- **Fix:** Insufficient stock means `stock < requested`. Write the rule once, in the service.

### 2. Null dereference for an unknown product — **BUG**
- **Where:** `var p = _db.Products.FirstOrDefault(...)` (line 110) returns `null` when the id does not exist,
  and line 111 immediately reads `p.Stock`. The same pattern repeats at 172–173, 205–206 and 212–214.
  The compiler even warns about it (CS8602) and a `#pragma warning restore` was left in the file instead of a fix.
- **Consequence:** `productId: 999` produces an unhandled `NullReferenceException`, HTTP 500, and — in
  Development — a stack trace with the server's file paths in the response body. A client mistake is
  reported as a server crash, and on-call gets paged for it.
- **Evidence:** request A in [`02-original-api-manual-requests.txt`](docs/evidence/02-original-api-manual-requests.txt).
- **Fix:** Load all requested products once, then check every requested id against the result. An unknown id
  returns `404 Not Found` with a ProblemDetails body.

### 3. Discount boundary at 5,000 — **BUG**
- **Where:** `if (previewSubtotal > 5000)` (line 144) and `if (subtotal > 5000)` (line 221).
- **Consequence:** The requirement says "at least 5,000". An order of exactly 5,000 (4 laptops) is charged
  5,900 instead of 5,310 — the customer is overcharged by 590.
- **Evidence:** request B in [`02-original-api-manual-requests.txt`](docs/evidence/02-original-api-manual-requests.txt)
  returns `"subtotal":5000.0,"discount":0,"tax":900.00,"total":5900.00`.
- **Fix:** `subtotal >= DiscountThreshold`, with the threshold defined in one place.

### 4. Duplicate product lines oversell stock, and the evidence is erased — **BUG**
*(Found during review; it was not one of the bugs requested in the prompt.)*
- **Where:** Stock is checked line by line (lines 100–141, 166–201), never against the **total** units of
  a product across lines. Then lines 210–219 "verify" stock and, if it went negative, silently set it to 0.
- **Consequence:** Two lines of 3 docks each pass the check (3 ≤ 5 twice), 6 docks are sold while only 5
  exist, and the clamp hides the negative stock. Nobody finds out until a customer's parcel is short.
- **Evidence:** request C in [`02-original-api-manual-requests.txt`](docs/evidence/02-original-api-manual-requests.txt)
  returns `201 Created` for 6 units.
- **Fix:** Sum requested units per product before checking stock. Remove the clamp: if stock would go
  negative, the order must be rejected, not "corrected". Add a database `CHECK (Stock >= 0)` constraint as
  the last line of defence.

## Reliability and data integrity

### 5. Four empty `catch { }` blocks
- **Where:** line 26 (reading the body), 93 (loading the customer), 239 (saving the order), 257 (writing the log file).
- **Consequence:**
  - Line 93: if the database is down, the exception is swallowed, `customer` stays `null`, and the client
    gets **404 "Customer not found"** — an outage is reported as a client error.
  - Line 239: if saving the order fails, execution carries on as if it had succeeded. Stock has
    **already** been decremented and committed (line 207). The failed order is still pending in EF's
    change tracker, so the next `SaveChanges` (line 245) typically throws the same error as an unhandled
    500 — or, if the first failure was transient, the code continues with `order.Id` still 0 (line 243).
    Either way inventory is lost and the real cause was thrown away at line 239.
  - Line 26: malformed JSON and "body is null" both become the same vague message; the real parse error is lost.
  - Line 257: logging failures disappear silently.
- **Fix:** Remove all four. Let ASP.NET Core bind the body (it returns 400 for malformed JSON). Let real
  failures propagate to a global exception handler that returns a 500 ProblemDetails and logs the exception.
  The only `catch` left is a narrow `catch (DbUpdateConcurrencyException)` that logs and returns 409.

### 6. No transaction around the order
- **Where:** `SaveChanges()` runs once per stock line (207), possibly again per clamp (216), once for the
  order (237) and once per order item (245).
- **Consequence:** A failure halfway leaves stock reduced with no order, or an order with only some items.
  Two concurrent requests can both read stock 5 and both sell 5 (lost update).
- **Fix:** Build the whole order in memory and call `SaveChangesAsync` **once** — EF Core wraps a single
  `SaveChanges` in a database transaction, so it is all-or-nothing. Mark `Product.Stock` as a concurrency
  token so a concurrent change makes the save fail (→ 409, "please retry") instead of overselling.

## Performance

### 7. Synchronous EF Core calls in an async method, no cancellation
- **Where:** `FirstOrDefault`, `ToList`, `SaveChanges` throughout (lines 91, 110, 159, 172, 205, 207, 212, 237, 245).
- **Consequence:** The method is `async` but every database call blocks a thread-pool thread while waiting
  on I/O. Under load this causes thread-pool starvation (slow responses for *all* endpoints). With no
  `CancellationToken`, a client that disconnects still makes the server finish all the work.
- **Fix:** `FirstOrDefaultAsync`, `ToListAsync`, `CountAsync`, `SaveChangesAsync`, all receiving the
  request's `CancellationToken` (bound automatically from `HttpContext.RequestAborted`).

### 8. N+1 queries
- **Where:** One query per line at line 110, again at 172, again at 205, again at 212.
- **Consequence:** A 50-line order runs ~200 product queries plus ~100 `SaveChanges` round trips.
- **Fix:** One query: `Products.Where(p => ids.Contains(p.Id))`, translated to SQL `WHERE Id IN (...)`.

### 9. Order number from `Orders.ToList().Count`
- **Where:** line 159.
- **Consequence:** Loads **every order row** into memory just to count them; gets slower forever.
  Two concurrent requests can also compute the same number.
- **Fix:** `CountAsync()` (SQL `COUNT(*)`), plus a **unique index** on `OrderNumber` so a duplicate fails
  loudly instead of being stored. (A proper sequence is noted under remaining risks.)

## Design, readability, maintainability

### 10. God method
- **Where:** `CreateOrder`, lines 19–289.
- **Consequence:** HTTP parsing, validation, pricing, inventory, persistence and logging are tangled. You
  cannot test the pricing rule without a database and an HTTP context; any change risks breaking an
  unrelated part.
- **Fix:** Three layers wired by dependency injection:
  - **Controller** (`Controllers/OrderController.cs`): maps the route, translates service results to HTTP.
  - **Service** (`Services/OrderService.cs`): validation and business rules; no HTTP, no SQL.
  - **Repository** (`Repositories/OrderRepository.cs`): EF Core queries and saving; no business rules.

### 11. `Task<object>` and anonymous response objects
- **Where:** signature line 19; every `return new { error = ... }`; success body lines 262–276.
- **Consequence:** The compiler cannot check the response shape; a renamed field breaks clients silently.
  OpenAPI cannot describe the endpoint. Errors use a home-made `{ "error": ... }` format.
- **Fix:** `Results<Created<OrderResponse>, ValidationProblem, ProblemHttpResult>` with an `OrderResponse`
  record. Errors use the RFC 7807 ProblemDetails format. Status codes stay the same.

### 12. Duplicated validation and pricing
- **Where:** item validation at 53–80 and again at 100–141; pricing at 143–149 and again at 220–227.
- **Consequence:** Two copies of each rule already disagree: the 999 per-line limit exists only in the
  second copy, and the first copy's limit (`> 50` items) is not rechecked. Fixing a rule in one place and
  not the other is exactly how bug #3 would survive a "fix".
- **Fix:** Validate once; calculate totals once.

### 13. Magic numbers
- **Where:** 50, 5000 (units), 999, 5000 (threshold), 0.10m, 0.18m, 500000, 1001 — lines 46, 82, 108, 144,
  146, 148, 151, 159, 221, 223, 226.
- **Consequence:** "Change GST to 12%" means hunting for `0.18m` in several places; `5000` means two
  different things (units and rupees).
- **Fix:** Named constants in one `OrderRules` class.

### 14. Deep nesting (arrow code)
- **Where:** lines 95–288, up to seven levels of `if/else`; the 404 for "customer not found" is 190
  lines away from the `if` that decides it.
- **Consequence:** Hard to read, hard to see which `else` belongs to which `if`.
- **Fix:** Guard clauses: check, return early, keep the happy path un-indented.

### 15. No structured logging
- **Where:** `Console.WriteLine` (259) and `File.AppendAllText("orders.log", ...)` (248–257).
- **Consequence:** Console output is not routed through the logging pipeline (no levels, no filters, no
  sinks). The log file uses local time (`DateTime.Now`), is written relative to the process's working
  directory, is not thread-safe, and its failures are swallowed.
- **Fix:** `ILogger<OrderService>` with message templates, e.g.
  `"Created order {OrderNumber} for customer {CustomerId}, total {Total}"`. No personal data (name, email) is logged.

### 16. DbContext injected directly into the controller
- **Where:** constructor, lines 7–12.
- **Consequence:** No seam for tests: the only way to exercise the logic is a real database plus an HTTP context.
- **Fix:** The controller depends on `OrderService`; the service depends on `IOrderRepository`. Unit tests
  use a small hand-written fake repository (no mocking library needed).

### 17. Rounding after the total is computed
- **Where:** lines 227–233 compute `total` from unrounded values, then round each field separately.
- **Consequence:** For prices with paise, `subtotal - discount + tax` in the response may not equal
  `total` by 0.01. Accounting reconciliations notice this.
- **Fix:** Round discount and tax as they are calculated (2 dp, `MidpointRounding.AwayFromZero`), then
  `total = subtotal - discount + tax` exactly.

### 18. Zero tests
- **Consequence:** Bugs 1–4 shipped. Nothing stops them from coming back.
- **Fix:** 3 unit tests on `OrderService` + 1 `WebApplicationFactory` integration test (see README).

---

## Deliberate API changes (reviewer attention)

The success response (`201`, same JSON field names) and all status codes are preserved, **except**:

| Situation | Before | After | Why |
|-----------|--------|-------|-----|
| Unknown product id | 500 + stack trace | 404 ProblemDetails | Bug #2 |
| Quantity == stock | 409 | 201 | Bug #1 |
| Same product on several lines exceeding stock | 201 (oversold) | 409 | Bug #4 |
| Concurrent stock change during save | silent lost update | 409 "please retry" | Smell #6 |
| Error body shape | `{ "error": "..." }` | ProblemDetails / ValidationProblemDetails | Smell #11 |
| `orders.log` file | written | removed (structured logs instead) | Smell #15 |

## Out of scope (noted, not changed)

- `Program.cs` deletes and recreates the database on every start (`EnsureDeleted`/`EnsureCreated`). Fine for
  this exercise, never acceptable in production. Migrations would replace it.
- Order numbers still come from `COUNT(*) + 1001`; the unique index makes duplicates fail instead of being
  stored, but a database sequence would be the real fix.
- NuGet reports known vulnerabilities in transitive packages (`SQLitePCLRaw.lib.e_sqlite3` 2.1.11,
  `System.Security.Cryptography.Pkcs` 9.0.0) pulled in by EF Core 10.0.0. Upgrading needs approval.
- No authentication/authorization: any caller can place an order for any `customerId`.
