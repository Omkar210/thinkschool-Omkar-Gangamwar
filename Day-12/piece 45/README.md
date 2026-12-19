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
| 4 | Full test run, final README, PR | done (README and tests; PR on request) |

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

- `IQuoteRepository.GetByIdsAsync` was no longer called by anything after this phase (it is used again by the batch endpoint, see "Extra feature" below). I had left it in place:
  deleting it is a cleanup I was not asked for, and the repository interface is outside this exercise.
- The read handler is not unit-tested with fakes: its value is the SQL it produces, which only a real SQL Server test
  checks, so it is covered by the integration tests above.
- The read model is a projection query, not a separate table. Reads are always current. A stored read model would be
  faster for huge collections but would need to be updated on every write, which is more moving parts than this exercise asks for.

## Extra feature: `GET /api/quotes/batch` (puts `GetByIdsAsync` to work)

After phase 3 nothing called `IQuoteRepository.GetByIdsAsync`. The method was not empty: it holds the code
`db.Quotes.AsNoTracking().Where(q => ids.Contains(q.Id)).ToListAsync(ct)`, which EF Core turns into one
`WHERE [Id] IN (...)`. It was only unused. I made it a feature: several quotes by id in one request.

```
GET /api/quotes/batch?ids=3&ids=1&ids=2        (public, like GET /api/quotes)
200 { "items": [ {id, author, text}, ... ], "missingIds": [ ... ] }
```

| Rule | Behaviour |
|---|---|
| Order | items come back in the order the ids were asked for |
| Same id twice | looked up and returned once |
| Unknown or soft-deleted id | listed in `missingIds`; the other quotes are still returned (200) |
| No ids, an id that is 0 or negative, not a number | 400 |
| More ids than `QuotesOptions.MaxPageSize` (default 100) | 400 (same limit that caps `GET /api/quotes`) |
| SQL | one command for any number of ids |

Files: `Contracts/QuoteBatchResponse.cs`, a new `MapGet("/batch", ...)` in `Extensions/QuoteEndpointRouteBuilderExtensions.cs`
(the route cannot clash with `/{id:int}`), and `QuotesApi.Tests.Integration/QuoteBatchEndpointTests.cs`.

Test first: the 10 test cases were written before the endpoint and **all 10 failed** (route missing); after the endpoint,
**all 10 passed**. They cover order, duplicates, missing and soft-deleted ids, exactly 1 SQL command for 8 ids, no ids,
ids 0 / -5 / (1 and 0), 101 ids, and `ids=abc`.

This endpoint is an extra, requested after phase 3. It is plain (repository plus endpoint), not part of the command/query split.

## The exercise answer in one place

### The command handler (write side)

`QuotesApi/Commands/AddCollectionItemHandler.cs`, the "add a quote to a collection" command:

```csharp
public sealed class AddCollectionItemHandler
{
    private readonly ICollectionRepository _collections;
    private readonly IQuoteRepository _quotes;
    private readonly IClock _clock;
    private readonly IAuthorizationService _authorization;

    public AddCollectionItemHandler(
        ICollectionRepository collections,
        IQuoteRepository quotes,
        IClock clock,
        IAuthorizationService authorization)
    {
        _collections = collections;
        _quotes = quotes;
        _clock = clock;
        _authorization = authorization;
    }

    public async Task<CollectionCommandResult> HandleAsync(AddCollectionItemCommand command, CancellationToken ct)
    {
        var collection = await _collections.GetByIdAsync(command.CollectionId, ct);

        if (collection is null)
            return CollectionCommandResult.Failed(CollectionCommandStatus.CollectionNotFound);

        // Only the collection's owner may change its items. Checked before looking at the
        // quote id, so a non-owner learns nothing about which quote ids exist.
        AuthorizationResult allowed = await _authorization.AuthorizeAsync(
            command.Caller, collection, QuotePolicies.CanChangeOwnCollection);
        if (!allowed.Succeeded)
            return CollectionCommandResult.Failed(CollectionCommandStatus.Forbidden);

        // A quote is a separate aggregate: the collection only stores its id, so checking that
        // the quote exists is the handler's job. Non-positive ids skip the lookup and are
        // rejected by the aggregate itself with a 400.
        if (command.QuoteId > 0 && await _quotes.GetByIdAsync(command.QuoteId, ct) is null)
            return CollectionCommandResult.Failed(CollectionCommandStatus.QuoteNotFound);

        // The time comes from the injected clock, not DateTime.UtcNow, so tests can fix it.
        // The domain stores a UTC DateTime, hence .UtcDateTime.
        collection.AddItem(command.QuoteId, _clock.UtcNow.UtcDateTime); // throws DomainException if a rule breaks

        await _collections.UpdateAsync(collection, ct);

        return CollectionCommandResult.Done(collection);
    }
}
```

with its command (`CollectionCommands.cs`):

```csharp
public sealed record AddCollectionItemCommand(int CollectionId, int QuoteId, ClaimsPrincipal Caller);
```

and the thin endpoint that calls it:

```csharp
        group.MapPost("/{id:int}/items", async (
            AddCollectionItemHandler handler,
            ClaimsPrincipal user,
            int id,
            AddCollectionItemRequest request,
            CancellationToken ct) =>
        {
            CollectionCommandResult result = await handler.HandleAsync(
                new AddCollectionItemCommand(id, request.QuoteId, user), ct);

            return result.Status switch
            {
                CollectionCommandStatus.CollectionNotFound => CollectionNotFound(id),
                CollectionCommandStatus.Forbidden => Results.Forbid(),
                CollectionCommandStatus.QuoteNotFound => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Quote not found",
                    detail: $"Quote {request.QuoteId} does not exist."),
                _ => Results.Ok(ToResponse(result.Collection!))
            };
        })
```

### The query and the read model (read side)

`QuotesApi/Queries/GetCollectionQuotesHandler.cs`, the query handler. Its answer, `CollectionQuotesResponse`, is the read model:

```csharp
// the query
public sealed record GetCollectionQuotesQuery(int CollectionId);

// the read model (Contracts/CollectionContracts.cs)
public record CollectionQuotesResponse(int Id, string Name, IReadOnlyList<QuoteResponse> Quotes);
public record QuoteResponse(int Id, string Author, string Text);

// the handler
public sealed class GetCollectionQuotesHandler
{
    private readonly QuotesDbContext _db;

    public GetCollectionQuotesHandler(QuotesDbContext db)
    {
        _db = db;
    }

    /// <summary>The read model, or null if no collection has this id.</summary>
    public async Task<CollectionQuotesResponse?> HandleAsync(GetCollectionQuotesQuery query, CancellationToken ct)
    {
        // The collection row and its quotes in one round trip. "Quotes" is a collection inside the
        // projection, which EF translates to a join and groups back together when it reads the rows.
        var page = await _db.Collections
            .AsNoTracking()
            .Where(collection => collection.Id == query.CollectionId)
            .Select(collection => new
            {
                collection.Id,
                collection.Name,
                Quotes = (
                    from item in collection.Items
                    join quote in _db.Quotes on item.QuoteId equals quote.Id
                    // AddedAt first; the item's database id breaks ties (rows are inserted in the
                    // order they were added), so the order is the same every time.
                    orderby item.AddedAt, EF.Property<int>(item, "Id")
                    select new QuoteResponse(quote.Id, quote.Author, quote.Text)).ToList()
            })
            .SingleOrDefaultAsync(ct);

        if (page is null)
            return null;

        return new CollectionQuotesResponse(page.Id, page.Name, page.Quotes);
    }
}
```

### What got simpler

**The write handler now only protects rules (find, owner, quote exists, one aggregate call, save) and the read handler only
shapes data (one query, no aggregate, no tracking), so each is half the size of the old endpoint lambda and can be tested alone.**

More concretely:

| Before | After |
|---|---|
| The read endpoint loaded the whole `Collection` aggregate, then the quotes, then rebuilt the order in a dictionary (2 SQL commands, about 20 lines) | one query, 1 SQL command, 6 columns, the order comes from `ORDER BY` |
| The write rules (owner, quote exists, not found) lived inside endpoint lambdas, testable only with a web host and SQL Server | 12 unit tests with fakes, about 190 ms for all of them |
| One lambda mixed HTTP, rules and data access | endpoint = HTTP, handler = rules, aggregate = invariants, read handler = data shape |

## Phase 4: tests and results log

| Check | Command | Actual result |
|---|---|---|
| Whole solution, Release | `dotnet test QuotesApi.slnx -c Release` | **255 unit passed, 140 integration passed**, 0 failed, 0 skipped, exit 0 |
| Baseline in phase 1 | same | 243 unit, 129 integration |
| Difference | | +12 handler unit tests, +1 read-model test, +10 batch endpoint tests |
| Read model test red then green | `TheReadModel_IsAnsweredByExactlyOneSqlCommand` | failed with `Expected: 1, Actual: 2` on the old path, passed on the new one |
| Batch tests red then green | `QuoteBatchEndpointTests` | 10 failed before the endpoint, 10 passed after |
| Not run | other databases than SQL Server in Testcontainers, load tests, a stored (separate table) read model | |

## Concepts, in plain words

- **CQRS (Command Query Responsibility Segregation):** use different code paths for changing data (commands) and for reading it
  (queries). "Lite" means the same database and no events: only the separation.
- **Command:** a record that says "do this" (`AddCollectionItemCommand`). It can fail by rule. It returns a status, not data for a screen.
- **Query:** a record that says "give me this" (`GetCollectionQuotesQuery`). It never changes anything.
- **Write model:** the `Collection` aggregate: normalized (quote ids only), validated, loaded with tracking so it can be saved.
- **Read model:** `CollectionQuotesResponse`: denormalized (quote text copied next to the collection), built for one screen, never saved.
- **Handler:** a plain class with one `HandleAsync` method for one command or query. Registered in dependency injection (scoped,
  because it uses the scoped `DbContext` and repositories). Here there is no MediatR: the endpoint calls the handler directly.
- **Projection:** `Select(x => new Shape(...))` makes SQL read only the needed columns and skips change tracking.
- **`AsNoTracking`:** EF Core does not remember the loaded objects, so reads are cheaper and cannot be saved by accident.
- **Aggregate vs read model:** the aggregate guards rules when data changes; a read does not change data, so it does not need the aggregate.

Python comparison: in FastAPI you would have `create_collection(command)` services that use the domain model, and a separate
`get_collection_page(id)` that runs one SQL query (or `select(...)` in SQLAlchemy) returning a Pydantic model for the screen, not the ORM object.

## What if I change X

| Change | Expected effect | Basis |
|---|---|---|
| A second screen needs the collection with owner name | add a second query and read model; the commands do not change | design |
| Add MediatR | endpoints call `mediator.Send(command)` instead of the handler; behaviour and tests stay the same; one extra package and indirection | not tried |
| Store the read model in its own table | reads become a single row read; every write must also update that table (and can fail between the two) | not built |
| Handler uses `DateTime.UtcNow` instead of the clock | `CollectionClockTests` and the unit test for the clock time fail | tests exist |
| Remove `IsDeleted` filter from `Quote` | the read model would show deleted quotes (the join uses the global filter) | by reading the SQL |

## Playbook: when to split a feature into command and query

1. A screen needs data from several tables or with different names than the aggregate: use a read model.
2. The read path loads an aggregate only to copy fields out: replace it with a projection query.
3. A rule check sits inside an endpoint lambda: move it to a handler and test it with fakes.
4. Pin the current behaviour with tests first (here: the existing 129 integration tests), then move code, then run them again.
5. Count SQL commands in a test; a read model should be one.
6. Keep one model for both when the screen is the aggregate itself and there is no join: the split costs files.

## Mentor review questions, with short answers

1. **Why no MediatR?** The exercise needs a command handler and a read model, not a pipeline. Plain classes show the same split with no package.
2. **Why does the query handler use `DbContext` and not the repository?** The repository serves the aggregate, which exists to protect rules while changing data. A read changes nothing.
3. **Can a read model be out of date?** Not here: it is a query over the same tables. A separately stored read model could lag behind writes.
4. **Where do business rules live now?** Invariants (name, 50 items, duplicates) in the aggregate; "exists" and "owner" checks in the handlers.
5. **What did you not do?** A separate read table, event sourcing, MediatR behaviours (validation, logging), and a unit test of the query handler (it needs real SQL, so it has an integration test).

## Quiz (answers can wait)

1. Why did the read model test fail with `Expected: 1, Actual: 2` before the change?
2. Why does the `Forbidden` result for a non-owner come before the quote lookup?
3. What would break if the read handler used `DateTime.UtcNow` for ordering instead of `AddedAt`?
4. Why is `GetCollectionQuotesHandler` registered as scoped and not singleton?
5. Why does `/api/quotes/batch` not clash with `/api/quotes/{id:int}`?

## Limits

Everything ran against SQL Server 2022 in Docker through Testcontainers. The unit tests of handlers use fakes, so they
prove logic but not SQL. The read model is a live query, not a stored table. The batch endpoint is public and capped by
`MaxPageSize`; it was added on request and is not part of the command/query split. CI still builds piece 33 only.
