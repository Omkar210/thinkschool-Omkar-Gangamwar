# Day 12, piece 45: read models and CQRS-lite

Assignment: split one feature into a **write model** (normalized, validated) and a **read model** (denormalized,
shaped for the screen that uses it). No event sourcing: just separate command and query paths.
Exercise: paste the command handler, the query and read model, and one line on what got simpler.

This piece starts as a copy of the Quotes API from [piece 33](../../Day-05/piece%2033) (the clean Week-1 base).

## Design (approved)

Feature split: **Collections** (a named list of quote ids owned by one user).

| Side | Today (piece 33) | Target |
|---|---|---|
| Write | `Collection` aggregate (stores only quote ids, validates the name, rejects duplicates, owner policy). Endpoints load it, call one method, save it, and also do the "does the quote exist" and "is the caller the owner" checks inline. | Three commands (`CreateCollectionCommand`, `AddCollectionItemCommand`, `RemoveCollectionItemCommand`), each with a handler class. The endpoint only turns HTTP into a command and the result into a status code. The domain rules stay in the aggregate. |
| Read | `GET /api/collections/{id}/quotes` loads the whole aggregate, then a second query for the quotes, then puts them back in order in memory. At most 2 SQL commands. | `GetCollectionQuotesQuery` and its handler: one `AsNoTracking` projection query straight into the response shape. It never loads the aggregate. Target: exactly 1 SQL command. |

Decisions:

- **Plain handler classes, no MediatR.** The project rules say no extra NuGet package unless needed, and the exercise only
  needs a command handler and a read model. A handler is a class registered in dependency injection and called by the
  endpoint. No package is added.
- **HTTP contracts do not change.** Same URLs, same JSON, same status codes. All existing collection tests must keep passing.
- **Not building:** a separate denormalized table (it would need syncing on every write), event sourcing, MediatR pipelines,
  or new endpoints. The read model here is a projection query.

## Status

| Phase | What | State |
|---|---|---|
| 1 | Branch, copy piece 33, build, run the existing tests as the baseline | done |
| 2 | Write side: three commands and handlers, endpoints made thin | done |
| 3 | Read side: query and read model, 1 SQL command, same JSON | done |
| 4 | Full test run, final README, PR | not started |

## Phase 1: baseline

Copied `Day-05/piece 33` without `bin`, `obj` and its README. Nothing in the code was changed.

| Check | Command | Actual result |
|---|---|---|
| Build and all tests | `dotnet test QuotesApi.slnx -c Release` | **243 unit passed, 129 integration passed**, 0 failed, 0 skipped, exit 0 |

Existing tests that pin the collection behaviour (they must stay green through the whole piece):

| Test class | What it pins |
|---|---|
| `CollectionQuotesEndpointTests` (read side) | quotes come back with their text in the order they were added; a soft-deleted quote is left out; SQL commands at most 2 and do not grow with the number of quotes; an empty collection returns an empty list; an unknown collection is 404 |
| `CollectionRemoveItemEndpointTests` | removing a quote that is in the collection is 204; not in the collection is 404 |
| `CollectionClockTests` | add item uses the injected clock for `AddedAt` |
| `CollectionCancellationTests` | a client cancel during save returns 499 and saves nothing |
| `CollectionTests` (unit) | aggregate rules |
| `EndpointTests`, `SecurityMatrixTests` | create, add item, ownership and sign-in rules over HTTP |

Current read path, from `Extensions/CollectionEndpointRouteBuilderExtensions.cs`: `collections.GetByIdAsync` (tracked,
loads the items) then `quotes.GetByIdsAsync` (all quotes in one query) then a dictionary to restore the order. That is
the 2-command shape the new read model replaces.

## Phase 2: the write side (commands and handlers)

### What changed

| File | Change |
|---|---|
| `QuotesApi/Commands/CollectionCommands.cs` | three records: `CreateCollectionCommand`, `AddCollectionItemCommand`, `RemoveCollectionItemCommand`. Each carries its inputs and the `Caller` (the signed-in `ClaimsPrincipal`), so a handler does not depend on HTTP. |
| `QuotesApi/Commands/CollectionCommandResult.cs` | `CollectionCommandStatus` (`Done`, `CollectionNotFound`, `Forbidden`, `QuoteNotFound`, `QuoteNotInCollection`) and a result record that carries the changed collection when the status is `Done`. |
| `QuotesApi/Commands/CreateCollectionHandler.cs`, `AddCollectionItemHandler.cs`, `RemoveCollectionItemHandler.cs` | one plain class per command. Same steps, in the same order, as the endpoint lambdas had: find, check owner, check the quote exists, call ONE aggregate method, save. |
| `QuotesApi/Extensions/CollectionEndpointRouteBuilderExtensions.cs` | the three write endpoints now build a command, call the handler, and turn the status into an HTTP answer with a `switch`. The two read endpoints are unchanged (phase 3). |
| `QuotesApi/Extensions/InfrastructureServiceExtensions.cs` | the three handlers are registered as scoped services (they use the scoped repositories). No NuGet package was added. |
| `QuotesApi.Tests.Unit/CollectionCommandHandlerTests.cs` | 12 new tests of the handlers with fakes (no HTTP, no database). |

Where each rule lives now:

| Rule | Where |
|---|---|
| Name 3 to 80 characters, at most 50 items, no duplicate quote | `Collection` aggregate (unchanged, throws `DomainException`, which the middleware turns into 400) |
| Collection exists, caller is the owner, quote exists, quote is in the collection | the handlers (return a status) |
| Which HTTP status each status means, and the 404 titles | the endpoint (`switch`) |

HTTP behaviour is the same: same routes, JSON, status codes and problem titles. The only code that moved is the
decision logic.

### Tests

| Check | Command | Actual result |
|---|---|---|
| Handler unit tests alone | `dotnet test QuotesApi.Tests.Unit --filter "FullyQualifiedName~CollectionCommandHandlerTests"` | **12 passed** |
| Whole solution (proves HTTP behaviour did not change) | `dotnet test QuotesApi.slnx -c Release` | **255 unit passed (243 + 12 new), 129 integration passed**, 0 failed, 0 skipped |

What the 12 new tests check (each against the handler only):

- Create: valid name saves a collection owned by the caller (`local:7`); a token with no user id is `Forbidden` and saves
  nothing; a name of 2 characters throws `DomainException` and saves nothing.
- Add item: unknown collection, not the owner (and the quote is **not** looked up, so a non-owner learns nothing about quote
  ids), unknown quote, success (quote added with the clock's time, saved once), duplicate quote (throws, not saved).
- Remove item: unknown collection, not the owner (nothing removed), quote not in the collection, success.

Limit: these unit tests use fakes for the repositories, so they prove the handler logic, not the SQL. The integration tests
keep covering the SQL and the HTTP answers.

## Phase 3: the read side (query and read model)

### What changed

| File | Change |
|---|---|
| `QuotesApi/Queries/GetCollectionQuotesQuery.cs` | the query record: `GetCollectionQuotesQuery(int CollectionId)` |
| `QuotesApi/Queries/GetCollectionQuotesHandler.cs` | the handler. It uses `QuotesDbContext` directly (not the repository, not the aggregate) and runs **one** `AsNoTracking` projection query into `CollectionQuotesResponse`, the read model. Returns `null` if no collection has that id. |
| `QuotesApi/Extensions/CollectionEndpointRouteBuilderExtensions.cs` | `GET /api/collections/{id}/quotes` now calls the handler; `null` becomes the same 404 as before. The old code (load aggregate, load quotes, rebuild the order in a dictionary) is gone from the endpoint. |
| `QuotesApi/Extensions/InfrastructureServiceExtensions.cs` | `GetCollectionQuotesHandler` registered as scoped |
| `QuotesApi.Tests.Integration/CollectionQuotesEndpointTests.cs` | one new test, `TheReadModel_IsAnsweredByExactlyOneSqlCommand` |

The read model is the existing `CollectionQuotesResponse` (collection id, name, list of quote id, author, text). It already was the shape of
the screen, so **the HTTP contract did not change**: same URL, same JSON, same 404.

The write model and the read model now differ on purpose:

| | Write model (`Collection` aggregate) | Read model (`CollectionQuotesResponse`) |
|---|---|---|
| Holds | collection id, name, owner, items as **quote ids** and `AddedAt`, a version number | collection id, name, quotes with **author and text** |
| Shape | normalized (quote text lives only in `Quotes`) | denormalized for the screen (text copied next to the collection) |
| Rules | name length, 50 items, no duplicates, only the owner changes it | none: it cannot change anything |
| Loaded by | `ICollectionRepository` (tracked, so EF can save changes) | `QuotesDbContext` with `AsNoTracking` and `Select` |

### The test was written first

`TheReadModel_IsAnsweredByExactlyOneSqlCommand` creates 5 quotes and a collection, then counts the SQL commands one
`GET /api/collections/{id}/quotes` sends.

| Version | Result |
|---|---|
| Old read path (before the handler) | **failed**: `Expected: 1, Actual: 2` |
| New query handler | **passed** (1 command) |

The older test `TheNumberOfSqlCommands_DoesNotGrowWithTheNumberOfQuotes` (at most 2 commands for 20 quotes) still passes,
as do the tests for order of addition, soft-deleted quotes, empty collection and unknown collection (6 tests in that class).

### The SQL it sends (captured from the test; `docs/results/read-model-sql.txt`)

```sql
SELECT [c1].[Id], [c1].[Name], [s].[Id], [s].[Author], [s].[Text], [s].[Id0]
FROM (
    SELECT TOP(2) [c].[Id], [c].[Name]
    FROM [Collections] AS [c]
    WHERE [c].[Id] = @query_CollectionId
) AS [c1]
LEFT JOIN (
    SELECT [q0].[Id], [q0].[Author], [q0].[Text], [c0].[Id] AS [Id0], [c0].[AddedAt], [c0].[CollectionId]
    FROM [CollectionItems] AS [c0]
    INNER JOIN (
        SELECT [q].[Id], [q].[Author], [q].[Text]
        FROM [Quotes] AS [q]
        WHERE [q].[IsDeleted] = CAST(0 AS bit)
    ) AS [q0] ON [c0].[QuoteId] = [q0].[Id]
) AS [s] ON [c1].[Id] = [s].[CollectionId]
ORDER BY [c1].[Id], [s].[AddedAt], [s].[Id0]
```

Reading it: `Collections` gives the name; `LEFT JOIN` keeps a collection that has no quotes (an empty list, not a 404);
the inner `Quotes` subquery carries `IsDeleted = 0` (the global soft-delete filter, applied automatically); `ORDER BY ...
AddedAt, Id0` keeps the order the quotes were added. The `TOP(2)` is how EF Core implements `SingleOrDefaultAsync`.
Only 6 columns are read, no `OwnerId`, `IsDeleted` or `Version`.

### Tests

| Check | Command | Actual result |
|---|---|---|
| Read-side tests | `dotnet test QuotesApi.Tests.Integration --filter "FullyQualifiedName~CollectionQuotesEndpointTests"` | **6 passed** (1 new) |
| Whole solution | `dotnet test QuotesApi.slnx -c Release` | **255 unit passed, 130 integration passed**, 0 failed, 0 skipped |

### Leftovers and limits

- `IQuoteRepository.GetByIdsAsync` (and its implementation) is no longer called by anything. I left it in place:
  deleting it is a cleanup I was not asked for, and the repository interface is outside this exercise.
- The read handler is not unit-tested with fakes: its value is the SQL it produces, which only a real SQL Server test
  checks, so it is covered by the integration tests above.
- The read model is a projection query, not a separate table. Reads are always current. A stored read model would be
  faster for huge collections but would need to be updated on every write, which is more moving parts than this exercise asks for.
