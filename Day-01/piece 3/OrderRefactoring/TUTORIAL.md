# Tutorial — How `OrderController` was refactored, and why

This walks through every change in the order it was made. Read it next to
[`legacy/OrderController.cs`](legacy/OrderController.cs) and [`REFACTOR_NOTES.md`](REFACTOR_NOTES.md).
Where a C# idea has a close Python equivalent, the comparison is given.

**Contents**
0. [The order of work matters](#0-the-order-of-work-matters)
1. [Safety net first: an integration test that fails on the original](#1-safety-net-first)
2. [The target shape: Controller → Service → Repository](#2-the-target-shape)
3. [Typed contracts: request, response, results](#3-typed-contracts)
4. [The service: guard clauses, one pass, correct rules](#4-the-service)
5. [The repository: async EF Core, one query, one transaction](#5-the-repository)
6. [Exceptions: deleting the empty catches](#6-exceptions)
7. [Structured logging](#7-structured-logging)
8. [Wiring it together: dependency injection in Program.cs](#8-wiring-it-together)
9. [Unit tests with a fake repository](#9-unit-tests)
10. [CI](#10-ci)
11. [Doing this yourself next time](#11-doing-this-yourself-next-time)
12. [What would break this](#12-what-would-break-this)
13. [Mentor review questions](#13-mentor-review-questions)

---

## 0. The order of work matters

```
1. Preserve the original + the prompt     (done before this session: legacy/, docs/INITIAL_PROMPT.md)
2. Read it and write REFACTOR_NOTES.md     (no code changes yet)
3. Write a test that pins the bug, run it on the ORIGINAL, watch it fail for the right reason
4. Refactor
5. Run the same test, watch it pass; run the app and replay real requests
```

Step 3 is the one people skip. If you write the tests *after* the refactor, you only prove that the new
code does what the new code does. A test that failed on the original and passes on the refactor is proof
that you fixed something.

## 1. Safety net first

**Files:** `OrdersApi.Tests/Integration/OrdersApiFactory.cs`, `CreateOrderEndpointTests.cs`

```powershell
dotnet new xunit -o OrdersApi.Tests
dotnet add OrdersApi.Tests package Microsoft.AspNetCore.Mvc.Testing --version 10.0.0
dotnet add OrdersApi.Tests reference OrdersApi/OrdersApi.csproj
dotnet sln OrderRefactoring.slnx add OrdersApi.Tests/OrdersApi.Tests.csproj
```

`WebApplicationFactory<Program>` starts your real `Program.cs` **in memory**: the same middleware, DI and
routing, but requests go through an in-process `HttpClient` instead of a network port. Python comparison:
FastAPI's `TestClient(app)`.

Two details that make it a *good* integration test:

- **Isolated database.** The factory overrides the connection string with
  `builder.UseSetting("ConnectionStrings:OrdersDb", ...)`, pointing at a unique temp file, and deletes it in
  `Dispose`. Tests never touch your dev database or each other.
- **It only uses HTTP and the `DbContext`.** It does not reference any new class, so it compiled against the
  original code. That is how we got real "before" evidence:

  ```
  Failed …PostOrder_WhenQuantityEqualsAvailableStock_Returns201AndSellsOutProduct
  Expected 201 Created but got 409. Body: {"error":"Insufficient stock for USB-C Dock"}
  ```

  It failed **for the reason we expected** (the off-by-one), not because of a typo in the test. Always read
  the failure message before trusting a red test.

> **Gotcha hit on the way:** the first `dotnet test` failed with
> `SourceRoot.RevisionId … is not a valid commit hash`. This repo uses SHA-256 commit ids, which SourceLink
> does not understand. `OrdersApi.csproj` already had `<EnableSourceControlManagerQueries>false</…>`, so the
> same line was added to the test project. Lesson: when a new project fails and an old one does not, diff
> their `.csproj` files first.

## 2. The target shape

```
HTTP request
   │  ASP.NET Core: routing, JSON → CreateOrderRequest, CancellationToken, DI
   ▼
OrderController.CreateOrderAsync        "What HTTP status does this outcome deserve?"
   │  OrderService (injected)
   ▼
OrderService.CreateOrderAsync           "Is this order allowed, and what does it cost?"
   │  IOrderRepository (injected)
   ▼
OrderRepository                          "How do I read/write this with EF Core?"
   │  AppDbContext (injected)
   ▼
SQLite
```

A quick way to decide where code belongs: **what kind of change would force you to edit it?**

| If this changes… | …only this layer should change |
|------------------|--------------------------------|
| status codes, JSON error format, route | Controller |
| tax rate, discount rule, stock rule | Service (`OrderRules`, `OrderService`) |
| database engine, query shape, indexes | Repository / `AppDbContext` |

The original method changed for all three reasons, which is why it was 270 lines long.

**Why an interface for the repository but not for the service?** `IOrderRepository` exists because unit tests
need to swap in a fake (section 9). Nothing needs to swap `OrderService`, so an `IOrderService` would be an
extra file with no benefit (YAGNI). Add interfaces when something actually needs a second implementation.

**Why is the "controller" a static class and not an MVC `ControllerBase`?** The project uses Minimal APIs.
Switching to MVC would be a framework change with no benefit here. `OrderController` keeps the name the
assignment uses, but it is a static class with a `MapOrderEndpoints` extension method and one handler.

## 3. Typed contracts

**Files:** `Contracts/CreateOrderRequest.cs`, `Contracts/OrderResponse.cs`, `Controllers/OrderController.cs`

### Response: from `object` to a record

```csharp
// before
public async Task<object> CreateOrder(HttpContext ctx) { ... return new { orderId = order.Id, ... }; }

// after
public sealed record OrderResponse(int OrderId, string OrderNumber, ..., decimal Total);
```

A **positional record** is C#'s frozen dataclass — `@dataclass(frozen=True)` in Python. The constructor
parameters become read-only properties, and equality compares values. The JSON serializer turns
`OrderId` into `orderId` (camelCase is the ASP.NET Core default), so **the JSON field names are unchanged**
and existing clients keep working.

### Request: nullable on purpose

```csharp
public List<CreateOrderItemRequest?>? Items { get; set; }
```

With `<Nullable>enable</Nullable>`, `?` on a reference type means "may be null", and the compiler warns if
you use it without checking. A client *can* send `"items": null` or `"items": [null]`, so the type tells
the truth and the compiler forces the service to check. (Python analogy: `Optional[list[Optional[Item]]]`
with mypy in strict mode, except the C# compiler always runs it.)

### Results: the return type lists every possible response

```csharp
public static async Task<Results<Created<OrderResponse>, ValidationProblem, ProblemHttpResult>> CreateOrderAsync(
    CreateOrderRequest request, OrderService orderService, CancellationToken cancellationToken)
```

- `Results<A, B, C>` is a "one of these" type, like `Union[A, B, C]`. Returning anything else is a compile error.
- `TypedResults.Created(...)`, `TypedResults.ValidationProblem(...)` and `TypedResults.Problem(...)` produce
  those types. Prefer `TypedResults` over `Results` because the static types also feed OpenAPI.
- Errors use **ProblemDetails** (RFC 9457, formerly 7807): a standard JSON error format with `type`,
  `title`, `status`, `detail`, `traceId`. Clients can handle every API the same way instead of parsing a
  home-made `{ "error": "..." }`.
- `ValidationProblem` adds an `errors` dictionary keyed by field name, e.g.
  `{"items[0].quantity":["Quantity must be greater than zero."]}`, so a UI can highlight the bad field.

**Where do the parameters come from?** ASP.NET Core infers each one:
`CreateOrderRequest` (complex type, POST) → JSON body; `OrderService` (registered in DI) → container;
`CancellationToken` → `HttpContext.RequestAborted`. Compare FastAPI: a Pydantic body model plus
`Depends(get_service)`.

## 4. The service

**Files:** `Services/OrderService.cs`, `Services/OrderRules.cs`, `Services/CreateOrderResult.cs`

### 4.1 Guard clauses instead of arrow code

```csharp
// before: 7 levels deep, the 404 is 190 lines away from its if
if (customer != null) { if (customer.IsActive) { ... 180 lines ... } else { 403 } } else { 404 }

// after: check, return, continue un-indented
if (customer is null) { return CreateOrderResult.Failure(CreateOrderStatus.CustomerNotFound, ...); }
if (!customer.IsActive) { return CreateOrderResult.Failure(CreateOrderStatus.CustomerInactive, ...); }
// happy path continues here
```

`is null` is the recommended null check in modern C# (it cannot be broken by an overloaded `==`).

### 4.2 Results, not exceptions, for expected outcomes

"Customer not found" is not exceptional — it happens every day. The service returns a `CreateOrderResult`
with a `CreateOrderStatus` enum, and the controller maps each status to an HTTP code with a `switch`.
The service never mentions HTTP, so the same service could be used from a background job or a gRPC endpoint.
Exceptions are reserved for things that are actually broken (database down, a bug).

### 4.3 Validate once, in one place

`ValidateRequest` does every check that does not need the database, in one loop, and returns the **first**
problem with its field name (`items[2].quantity`). The original validated items twice with *different*
rules (the 999 limit existed only in the second copy). One copy cannot disagree with itself.

The compiler cannot see that `ValidateRequest` proved `Items` is non-null, so the next line says so explicitly:

```csharp
List<CreateOrderItemRequest> lines = request.Items!.Select(item => item!).ToList();
```

`!` (null-forgiving operator) only silences the warning; it does nothing at runtime. Use it only right
after a check that proves the value is not null, and leave a comment saying where that proof is.

### 4.4 The four business-rule bugs

| Bug | Fix in the service |
|-----|--------------------|
| Off-by-one | `if (product.Stock < unitsRequested)` — ordering exactly the stock is allowed |
| Null dereference | Products loaded into a dictionary; `TryGetValue` returns `false` for unknown ids → `ProductNotFound` |
| Discount boundary | `if (subtotal >= OrderRules.DiscountThreshold)` |
| Duplicate lines oversell | `SumUnitsByProduct` adds quantities per product **before** checking stock |

`TryGetValue` is the C# version of Python's `dict.get`, shaped for a language without tuples-by-default:

```csharp
if (!productsById.TryGetValue(productId, out Product? product)) { /* not found */ }
// Python: product = products_by_id.get(product_id); if product is None: ...
```

`out` means "the method writes this variable for you". In `SumUnitsByProduct`,
`TryGetValue(id, out int unitsSoFar)` leaves `unitsSoFar = 0` when the key is missing, which is exactly
`counts.get(id, 0)`.

### 4.5 Money

- `decimal`, never `double`, for money: `0.1m + 0.2m == 0.3m` is true; with `double` it is not.
- Discount and tax are rounded **when calculated** (`RoundMoney`, 2 dp, `MidpointRounding.AwayFromZero`),
  then `total = subtotal - discount + tax`. The response always adds up. `Math.Round`'s default is banker's
  rounding (0.125 → 0.12), which is surprising on invoices, so the mode is stated explicitly.
- All the numbers live in `OrderRules` as named `const`s. "Change GST to 12%" is now a one-line change.

## 5. The repository

**Files:** `Repositories/IOrderRepository.cs`, `Repositories/OrderRepository.cs`, `Data/AppDbContext.cs`

### 5.1 Async all the way, with cancellation

```csharp
// before (blocks a thread while SQLite works)
var p = _db.Products.FirstOrDefault(pr => pr.Id == line.ProductId);

// after
return await _db.Customers.AsNoTracking()
    .FirstOrDefaultAsync(customer => customer.Id == customerId, cancellationToken);
```

Python comparison: calling a blocking `requests.get` inside an `async def` FastAPI route — it blocks the
event loop. In .NET it blocks a thread-pool thread; under load the pool runs dry and *every* endpoint slows
down. `await …Async(...)` gives the thread back while the database works.

`CancellationToken` comes from the request. If the client disconnects, the token fires and EF Core stops
the query instead of finishing work nobody will read. Pass it to every `…Async` call; that is the whole job.

### 5.2 N+1 → one query

```csharp
// before: one SELECT per line, four times over
foreach (var line in req.Items) { var p = _db.Products.FirstOrDefault(...); }

// after: one SELECT for all lines
_db.Products.Where(product => productIds.Contains(product.Id)).ToListAsync(cancellationToken);
```

EF Core translates `Contains` into SQL `IN`. You can see the real SQL in the test log
([`03-all-tests-after-refactor.txt`](docs/evidence/03-all-tests-after-refactor.txt)) because EF logs
every command at Information level in Development:

```sql
SELECT "p"."Id", "p"."Name", "p"."Price", "p"."Stock"
FROM "Products" AS "p"
WHERE "p"."Id" = @productIds1        -- becomes IN (@p1, @p2, ...) with several ids
```

**Habit to build:** whenever you write a query inside a `foreach`, stop and ask whether one query before
the loop can replace it.

### 5.3 `AsNoTracking` vs tracked

EF's change tracker remembers every loaded entity so `SaveChanges` can work out what changed.

- The customer is only read → `AsNoTracking()` (cheaper).
- Products are **tracked on purpose**: the service does `product.Stock -= units`, and `SaveChangesAsync`
  writes those changes. This is why `SaveOrderAsync` saves stock updates even though it is only handed the
  order: the repository's `DbContext` is the **unit of work** for the whole request (both are scoped, one per
  request — see section 8).

### 5.4 One `SaveChanges` = one transaction

The original called `SaveChanges()` up to 2 + 2N times. Now the whole order is built in memory and saved once:

```csharp
_db.Orders.Add(order);                        // order.Items are inserted too (navigation property)
await _db.SaveChangesAsync(cancellationToken); // INSERT order, INSERT items, UPDATE stock — one transaction
```

EF Core wraps a single `SaveChanges` in a transaction automatically. Either everything is committed or
nothing is. No explicit `BeginTransaction` is needed.

### 5.5 Letting the database enforce the rules

In `AppDbContext.OnModelCreating`:

```csharp
modelBuilder.Entity<Product>().Property(product => product.Stock).IsConcurrencyToken();
```

EF now writes (from the real log):

```sql
UPDATE "Products" SET "Stock" = @p0
WHERE "Id" = @p1 AND "Stock" = @p2        -- @p2 = the stock value we read
```

If another request sold docks in between, zero rows match, EF throws `DbUpdateConcurrencyException`, the
transaction rolls back, and the service answers 409 "please retry". This is **optimistic concurrency**: no
locks, just "only update if nothing changed since I looked".

Also added: a `CHECK ("Stock" >= 0)` constraint (the database refuses negative stock even if a future bug
tries) and a unique index on `OrderNumber` (a duplicate number fails instead of being stored). Code can have
bugs; constraints are the last line of defence.

These are schema changes. The demo recreates the database on every start, so no migration was needed. In a
real project you would add an EF migration and review its SQL before applying it.

## 6. Exceptions

The original had four `catch { }` blocks. Each one turned a real problem into a wrong answer (database down →
"Customer not found"; save failed → stock lost). The rule:

> Catch an exception only if you can **do something useful** with that **specific** exception.
> Otherwise let it propagate to one global handler that logs it and returns 500.

| Original catch | What replaced it |
|----------------|------------------|
| `ReadFromJsonAsync` (line 26) | Removed. Model binding rejects bad JSON with 400 |
| load customer (93) | Removed. A database error becomes a logged 500, not a fake 404 |
| save order (239) | `catch (DbUpdateConcurrencyException)` only → log warning, return 409. Everything else propagates |
| write `orders.log` (257) | Removed together with the file (see section 7) |

The global handler is configured in `Program.cs`: `AddProblemDetails()` + `UseExceptionHandler(...)` give
every unhandled exception a ProblemDetails 500 body **without** a stack trace (the original leaked one).

### A bug I introduced, and how it was found

After the refactor, replaying the manual requests showed **malformed JSON returning 500** (the original gave
400). Debugging steps:

1. **Read the full error.** The app log said
   `BadHttpRequestException: Failed to read parameter "CreateOrderRequest request" from the request body as JSON`.
2. **Find the failing component.** In Development, Minimal APIs *throw* `BadHttpRequestException` (which
   carries `StatusCode = 400`) instead of writing the 400 directly, so you see the problem. The new
   `UseExceptionHandler()` caught it and used its default: 500.
3. **Smallest fix:**
   ```csharp
   app.UseExceptionHandler(new ExceptionHandlerOptions
   {
       StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
           ? badRequest.StatusCode
           : StatusCodes.Status500InternalServerError
   });
   ```
4. **Verify again:** malformed JSON → 400, empty body → 400, all tests green.

Lesson: tests cover what you thought of. Replaying real requests, including garbage ones, catches what you
didn't. Both results are recorded in [`04-refactored-api-manual-requests.txt`](docs/evidence/04-refactored-api-manual-requests.txt).

## 7. Structured logging

```csharp
// before
Console.WriteLine("Order created " + order.OrderNumber + " for customer " + customer.Id);

// after
_logger.LogInformation(
    "Created order {OrderNumber} (id {OrderId}) for customer {CustomerId}: {LineCount} lines, total {Total}",
    order.OrderNumber, order.Id, customer.Id, order.Items.Count, order.Total);
```

The `{Placeholders}` are **not** string interpolation. Do not write `$"...{order.OrderNumber}"` here. The
logger keeps each value as a named field, so a log system (Seq, Application Insights, Elastic) can answer
"all orders for CustomerId 1 over 5,000". Python comparison: `structlog`, or `logger.info("...", extra={...})`.

`ILogger<OrderService>` is injected by DI; the type parameter becomes the log category (`LegacyShop.OrderService`).
The customer's name and email are deliberately **not** logged (personal data).

## 8. Wiring it together

```csharp
string connectionString = builder.Configuration.GetConnectionString("OrdersDb")
    ?? throw new InvalidOperationException("Connection string 'OrdersDb' is not configured.");

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddScoped<IOrderRepository, OrderRepository>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddProblemDetails();
...
app.MapOrderEndpoints();
```

**Dependency injection in one paragraph:** each class says what it needs in its constructor
(`OrderService(IOrderRepository repository, ILogger<OrderService> logger)`). At startup you tell the
container which concrete class satisfies each need. On each request the container builds the chain
`OrderService → OrderRepository → AppDbContext` for you. No class calls `new` on its dependencies, which is
what lets the test pass in a fake instead.

**Lifetimes:**

| Lifetime | One instance per… | Used for |
|----------|-------------------|----------|
| Singleton | application | stateless, thread-safe things (e.g. `TimeProvider`) |
| **Scoped** | HTTP request | `DbContext` and anything that uses it |
| Transient | every injection | lightweight, stateless helpers |

`DbContext` is not thread-safe and must be scoped, so the repository and service are scoped as well. A
singleton that captured a scoped `DbContext` would share one context across all requests (the
"captive dependency" bug).

`??` is the null-coalescing operator: "use the left side, or if it is null, the right side" — Python's
`x if x is not None else y`. Here the right side throws, so a missing connection string fails at startup
with a clear message instead of failing on the first request.

The connection string moved from code to `appsettings.json`. That is what allows the integration test to
override it, and it keeps configuration out of code (a real connection string with a password would go in
user-secrets or environment variables, never in the repo).

## 9. Unit tests

**Files:** `OrdersApi.Tests/Unit/FakeOrderRepository.cs`, `OrderServiceTests.cs`

```csharp
[Fact]
public async Task CreateOrderAsync_WhenSubtotalIsExactlyDiscountThreshold_AppliesTenPercentDiscount()
{
    // Arrange
    CreateOrderRequest request = OrderFor(ActiveCustomerId, (productId: 4, quantity: 4)); // 4 x 1,250
    // Act
    CreateOrderResult result = await _service.CreateOrderAsync(request, CancellationToken.None);
    // Assert
    Assert.Equal(500.00m, result.Order!.Discount);
    Assert.Equal(5310.00m, result.Order.Total);
}
```

- **xUnit basics:** `[Fact]` = one test (pytest: a `test_` function). A new instance of the test class is
  created for **every** test, so the constructor is the per-test setup (pytest: a function-scoped fixture).
  Tests cannot leak state into each other.
- **Arrange / Act / Assert** keeps each test readable.
- **Names say scenario and expectation:** `Method_WhenCondition_ExpectedResult`. A failure in CI tells you
  what broke without opening the file.
- **A hand-written fake, not a mocking library.** `FakeOrderRepository` keeps customers and products in lists
  and records saved orders. Only the data access is faked; `OrderService` (the thing being tested) runs for
  real. It is 40 lines, has no new NuGet dependency, and you can read every line of it.
- **Assert on side effects too:** the oversell test checks that nothing was saved **and** that stock is
  still 5. A test that only checks the status could miss a half-done write.

| Layer | Test type | Count | Speed | What it proves |
|-------|-----------|-------|-------|----------------|
| Service rules | Unit (fake repository) | 3 | ms | Business logic is correct in isolation |
| Whole pipeline | Integration (`WebApplicationFactory` + real SQLite) | 1 | ~1–2 s | Routing, binding, DI, EF mapping, SQL and HTTP contract work together |

That is the testing pyramid: many fast unit tests, fewer slow integration tests. The unit tests cannot catch
a wrong EF mapping; the integration test can. The integration test is too slow to cover every pricing
edge case; the unit tests can.

## 10. CI

[`.github/workflows/day1-piece3-orders-api.yml`](../../../.github/workflows/day1-piece3-orders-api.yml)
runs on every push or PR that touches this folder: setup .NET 10 → restore → build (Release) → test, and
uploads the `.trx` result file. The README badge shows the latest result once the workflow has run on GitHub.

## 11. Doing this yourself next time

1. Copy the original somewhere it won't be edited. Commit it.
2. Read the whole method before touching it. For each smell write *what / consequence / fix* — the
   consequence is the part reviewers care about.
3. Run the code and send it real requests, including boundary values (exactly the limit, one over, zero,
   null, unknown id, the same id twice). Save the output.
4. Write one test through the public surface (HTTP) that pins the worst bug. Run it on the original and
   check that it fails **for the right reason**.
5. Draw the layers. For each line of the old method, ask "which layer owns this?"
6. Move code in small steps and build often. Fix bugs only when a test or a recorded request covers them.
7. Re-run everything, then replay the manual requests. Compare against the "before" output.
8. Update the notes with anything you found while doing it (bug #4 and the 500 regression were both found
   this way).

## 12. What would break this

- **Order numbers under real concurrency.** `COUNT(*) + 1001` can give two requests the same number. The
  unique index turns that into a 500 instead of a duplicate, but a database sequence (or using the
  generated `Id`) is the proper fix.
- **Price changes mid-order.** The price is read and used in the same request, but there is no concurrency
  token on `Price`. An admin price change between read and save is not detected.
- **Huge `customerId`/`productId` values** are fine (plain `int` lookups), but an `items` array with
  millions of entries is fully deserialized before the `50 lines` rule rejects it. A request size limit
  belongs in front of this.
- **SQLite + `decimal`:** SQLite has no decimal type; EF stores decimals as TEXT. Fine here, but
  `ORDER BY Total` or `SUM(Total)` in SQL would not behave numerically. A real deployment would use SQL Server
  or PostgreSQL.
- **No authentication:** anyone can order for any customer id.

## 13. Mentor review questions

**Q1. Why does the stock check use `<` but the old code used `<=`, and how do you know `<` is right?**
Insufficient stock means "fewer units than requested". With stock 5 and 5 requested, the order must succeed
and stock becomes 0. The integration test proves it end-to-end, and it failed on the original with 409.

**Q2. Where is the transaction? I don't see `BeginTransaction`.**
`SaveChangesAsync` runs all pending INSERTs and UPDATEs in one transaction automatically. The service builds
the order, its items and the stock changes in memory, and the repository calls `SaveChangesAsync` exactly once.

**Q3. Two customers buy the last dock at the same moment. What happens?**
Both read stock 1. The first save runs `UPDATE … WHERE Id = 5 AND Stock = 1` and succeeds. The second
matches zero rows because stock is now 0, so EF throws `DbUpdateConcurrencyException`, the transaction rolls
back, and that customer gets 409 "Stock changed… retry". The `CHECK (Stock >= 0)` constraint is a second guard.

**Q4. Why is there an `IOrderRepository` interface but no `IOrderService`?**
The repository needs a second implementation (the unit-test fake). The service does not, so an interface would
be ceremony. If a second implementation is ever needed, extracting one is a five-minute change.

**Q5. You kept one `try/catch`. Isn't that what you were told to remove?**
The rule was "no empty, broad catches". This catch is narrow (`DbUpdateConcurrencyException` only), logs the
exception with context, and turns a known, recoverable situation into a meaningful 409. Every other exception
still propagates to the global handler.

---

### For the submission form

- **What I learned:** pin the bug with a test on the *original* before refactoring, so "fixed" is proven and
  not assumed; and replaying real requests after the refactor caught a regression (malformed JSON → 500) the
  tests didn't cover.
- **What would break this:** order numbers come from `COUNT(*) + 1001`, so two simultaneous orders can collide.
  The unique index turns that into an error instead of a duplicate, but it is still a 500 for the user.
