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
| 2 | Write side: three commands and handlers, endpoints made thin | not started |
| 3 | Read side: query and read model, 1 SQL command, same JSON | not started |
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
