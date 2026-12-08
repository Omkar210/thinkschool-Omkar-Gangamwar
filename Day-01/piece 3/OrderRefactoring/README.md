# Day 1 · Piece 3 — Refactor a god-method controller

[![OrdersApi tests](https://github.com/Omkar210/thinkschool-Omkar-Gangamwar/actions/workflows/day1-piece3-orders-api.yml/badge.svg)](https://github.com/Omkar210/thinkschool-Omkar-Gangamwar/actions/workflows/day1-piece3-orders-api.yml)

`POST /api/orders` for a small shop (ASP.NET Core 10 Minimal API, EF Core 10, SQLite), refactored from a
deliberately bad AI-generated controller into Controller → Service → Repository layers.

| What | Where |
|------|-------|
| Prompt given to the AI | [`docs/INITIAL_PROMPT.md`](docs/INITIAL_PROMPT.md) |
| Original AI-generated controller (untouched) | [`legacy/OrderController.cs`](legacy/OrderController.cs) |
| Code review: 18 smells, consequences, fixes | [`REFACTOR_NOTES.md`](REFACTOR_NOTES.md) |
| Step-by-step explanation of every change | [`TUTORIAL.md`](TUTORIAL.md) |
| Raw before/after evidence | [`docs/evidence/`](docs/evidence/) |
| CI workflow | [`.github/workflows/day1-piece3-orders-api.yml`](../../../.github/workflows/day1-piece3-orders-api.yml) |

## Structure

```
OrdersApi/
  Controllers/OrderController.cs     HTTP only: route + map result -> status code
  Services/OrderService.cs           business rules: validation, stock, pricing
  Services/OrderRules.cs             every business constant, once
  Services/CreateOrderResult.cs      service -> controller outcome
  Repositories/IOrderRepository.cs   data access the service needs
  Repositories/OrderRepository.cs    EF Core implementation
  Contracts/                         request and response types (JSON shape)
  Data/AppDbContext.cs               EF Core model, constraints, seed data
  Model/Models.cs                    entities
OrdersApi.Tests/
  Unit/OrderServiceTests.cs          3 unit tests (service + fake repository)
  Integration/CreateOrderEndpointTests.cs   1 WebApplicationFactory test (real HTTP pipeline + SQLite)
legacy/OrderController.cs            original, not compiled
```

## Run it

```powershell
cd "Day-01/piece 3/OrderRefactoring"
dotnet test OrderRefactoring.slnx
dotnet run --project OrdersApi     # listens on http://localhost:5080, DB recreated on each start
```

## Tests: fail on the original, pass after

| Test | Bug it guards | On the original | After |
|------|---------------|-----------------|-------|
| `PostOrder_WhenQuantityEqualsAvailableStock_Returns201AndSellsOutProduct` (integration) | off-by-one `Stock <= Quantity` | **FAIL**: `got 409 … Insufficient stock for USB-C Dock` ([log](docs/evidence/01-integration-test-on-original.txt)) | PASS |
| `CreateOrderAsync_WhenSubtotalIsExactlyDiscountThreshold_AppliesTenPercentDiscount` | `> 5000` instead of `>= 5000` | cannot compile (no service layer); same scenario via HTTP returns `discount 0, total 5900` ([log](docs/evidence/02-original-api-manual-requests.txt), B) | PASS |
| `CreateOrderAsync_WhenProductDoesNotExist_ReturnsProductNotFoundAndSavesNothing` | null dereference | cannot compile; via HTTP: `NullReferenceException`, 500 (A) | PASS |
| `CreateOrderAsync_WhenSameProductOnTwoLinesExceedsStock_…` | per-line stock check oversells | cannot compile; via HTTP: `201`, 6 sold of 5 (C) | PASS |

The integration test was written first and run unchanged against both versions. The unit tests target
`OrderService`, which does not exist in the original architecture, so their "before" evidence is the same
scenario sent over HTTP to the original API. Full run: [`03-all-tests-after-refactor.txt`](docs/evidence/03-all-tests-after-refactor.txt).

## API examples (actual responses, refactored API)

Success — 4 laptops, subtotal exactly 5,000, discount now applied:

```http
POST /api/orders
Content-Type: application/json

{"customerId":1,"items":[{"productId":4,"quantity":4}]}
```
```json
HTTP 201
{"orderId":1,"orderNumber":"ORD-1001","customerId":1,"customerName":"Asha Verma","status":"PENDING",
 "createdAt":"2026-12-08T03:51:07.7148425Z",
 "items":[{"productId":4,"name":"Laptop","quantity":4,"unitPrice":1250.0,"lineTotal":5000.0}],
 "subtotal":5000.0,"discount":500.00,"tax":810.00,"total":5310.00}
```

Validation error (names the failing field):

```json
HTTP 400
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.",
 "status":400,"errors":{"items[0].quantity":["Quantity must be greater than zero."]},"traceId":"00-82a1…-00"}
```

Not enough stock:

```json
HTTP 409
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.10","title":"Insufficient stock","status":409,
 "detail":"Insufficient stock for USB-C Dock: requested 6, available 5.","traceId":"00-cad3…-00"}
```

All nine scenarios: [`04-refactored-api-manual-requests.txt`](docs/evidence/04-refactored-api-manual-requests.txt).

| Status | When |
|--------|------|
| 201 | Order created |
| 400 | Malformed JSON, or a validation rule failed (ValidationProblemDetails with field name) |
| 403 | Customer is inactive |
| 404 | Customer or product does not exist |
| 409 | Not enough stock, or stock changed concurrently (retry) |
| 500 | Unexpected error (logged; ProblemDetails body, no stack trace) |

## Known limitations

See "Out of scope" in [`REFACTOR_NOTES.md`](REFACTOR_NOTES.md): database recreated on start, order
numbers from `COUNT(*)`, transitive NuGet vulnerability warnings, no authentication.
