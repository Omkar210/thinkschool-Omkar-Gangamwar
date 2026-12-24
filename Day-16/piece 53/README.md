# Day 16 / piece 53 - State management, signals first

Copy of piece 52 with the quotes list state moved into one signal store, against the real Week-1 API (`Day-12/piece 46`).
Run: `cd quotes-web; npm install; npm start` (API on :5282, or set `QUOTES_API_URL`). Tests: `npm test -- --watch=false`.

## 1. Brief to the agent

> Move the quotes list state into a signal-based store service; no NgRx. Real API: `GET /api/quotes?page=N&size=N` returns `{ page, size, totalCount, items: [{ id, author, text }] }`; `GET /api/quotes/{id}` returns `{ id, author, text }` or 404; `POST /api/quotes` `{ author, text }` needs a bearer token and returns 201, or 400 `{ errors: { author?, text? } }`. The store owns page, size, status, rows, totalCount and the error. State is private; screens get read-only signals. Handle loading, empty, error and retry; a slow old response must never replace a newer one; after a create the list must refresh. `QuoteService` stays HTTP only. Use the Angular MCP server's best practices. Write tests for concurrency and for a changed API contract. Also draft the rule for when to adopt NgRx.

**Angular MCP server** (`ng mcp`, configured in `.vscode/mcp.json`): it offered `ai_tutor`, `get_best_practices`, `search_documentation`, `find_examples`, `list_projects`, `onpush_zoneless_migration`. `get_best_practices` asked for signals for state, `computed()` for derived values and `update`/`set` rather than `mutate`; the store follows that. `search_documentation` for "untracked signals inside effect" found nothing.

## 2. Agent output

**`src/app/quotes/quotes.store.ts`**
```ts
import { Injectable, computed, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, Subject, catchError, map, of, switchMap, tap } from 'rxjs';
import { ApiError } from '../core/api-error';
import { Quote, QuotePage } from './quote.models';
import { QuoteService } from './quote.service';

export type QuotesStatus = 'idle' | 'loading' | 'loaded' | 'error';

interface PageRequest {
  page: number;
  size: number;
}

interface QuotesState {
  request: PageRequest | null; // the page the screen is asking for
  status: QuotesStatus;
  items: Quote[];
  totalCount: number;
  errorMessage: string;
}

const initialState: QuotesState = {
  request: null,
  status: 'idle',
  items: [],
  totalCount: 0,
  errorMessage: '',
};

type PageResult = { ok: true; page: QuotePage } | { ok: false; message: string };

// The type on http.get<QuotePage>() is only a promise to the compiler: nothing checks the JSON
// at run time. An empty body, or a renamed "items" / "totalCount", becomes an error here.
function toResult(response: QuotePage | null): PageResult {
  if (Array.isArray(response?.items) && typeof response.totalCount === 'number') {
    return { ok: true, page: response };
  }
  return { ok: false, message: 'The API sent an unexpected answer for the quotes list.' };
}

// The one place that holds the quotes list state. Screens read the signals and call the
// methods; only this class can change the state.
@Injectable({ providedIn: 'root' })
export class QuotesStore {
  private readonly quoteService = inject(QuoteService);
  private readonly state = signal<QuotesState>(initialState);
  private readonly requests = new Subject<PageRequest>();

  readonly status = computed(() => this.state().status);
  readonly quotes = computed(() => this.state().items);
  readonly totalCount = computed(() => this.state().totalCount);
  readonly errorMessage = computed(() => this.state().errorMessage);
  readonly isEmpty = computed(() => this.state().status === 'loaded' && this.state().items.length === 0);

  constructor() {
    this.requests
      .pipe(
        // switchMap drops the previous request, so a slow old answer can never replace a newer one.
        switchMap((request) =>
          this.quoteService.getPage(request.page, request.size).pipe(
            map(toResult),
            // Caught inside switchMap: an error here must not end the outer stream.
            catchError((error: ApiError) => of<PageResult>({ ok: false, message: error.message })),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => (result.ok ? this.succeed(result.page) : this.fail(result.message)));
  }

  // GET /api/quotes?page=&size=
  load(page: number, size: number): void {
    this.state.update((state) => {
      // Same page again (back from a detail, or after a create): keep the rows and refresh
      // quietly. A different page: never show the old rows under the new page number.
      const keepRows =
        state.status === 'loaded' && state.request?.page === page && state.request.size === size;
      return {
        ...state,
        request: { page, size },
        status: keepRows ? 'loaded' : 'loading',
        items: keepRows ? state.items : [],
        errorMessage: '',
      };
    });
    // untracked: load() is called from a component effect. Signals read while the request
    // starts (an interceptor reads the token) must not become dependencies of that effect.
    untracked(() => this.requests.next({ page, size }));
  }

  // Asks for the current page again. Does nothing before the first load.
  reload(): void {
    const request = untracked(this.state).request;
    if (request) {
      this.load(request.page, request.size);
    }
  }

  // True when the state on screen answers this page and size.
  holds(page: number, size: number): boolean {
    const request = this.state().request;
    return request?.page === page && request.size === size;
  }

  // untracked: the detail screen calls this inside an effect that also starts a request. A
  // tracked read would repeat that request every time the list changed.
  cachedQuote(id: number): Quote | null {
    return untracked(this.state).items.find((quote) => quote.id === id) ?? null;
  }

  // POST /api/quotes. The page is reloaded instead of adding the row by hand, because only the
  // server knows which page the new quote lands on and what totalCount is now.
  create(author: string, text: string): Observable<Quote> {
    return this.quoteService.create(author, text).pipe(tap(() => this.reload()));
  }

  private succeed(response: QuotePage): void {
    this.state.update((state) => ({
      ...state,
      status: 'loaded',
      items: response.items,
      totalCount: response.totalCount,
    }));
  }

  private fail(message: string): void {
    this.state.update((state) => ({ ...state, status: 'error', errorMessage: message }));
  }
}
```

The list screen now only says what it wants:

```ts
effect(() => this.store.load(this.page(), this.pageSize()));
```

`quote-list.ts` reads `store.quotes`, `status`, `totalCount`, `errorMessage`, `isEmpty`; both create forms call `store.create()`; the detail screen calls `store.cachedQuote(id)`. `QuoteService` lost its change counter and page cache.

### When I would move to NgRx

Stay with a signal service while one feature owns the data and I can read the whole store in one sitting (this one is about 130 lines, three screens).

Move to **NgRx SignalStore** when any one of these is true:
1. Three or more features hand-write the same status / error / cache code.
2. The same quotes are edited from three or more places and need optimistic updates with rollback.
3. One store passes about 250 lines or needs a second store's data to stay correct.

Move to **full NgRx Store** (actions, reducers, effects) only when:
1. One event must update three or more unrelated stores (for example sign-out, or a server push).
2. We need a log of every state change to debug or audit production problems.

Not reasons on their own: the app has many screens, it calls HTTP, or it is "enterprise".

## 3. Verification log

Real API from `Day-12/piece 46` on :5299, throwaway SQL Server container, 12 seeded quotes, dev server on :4400.

| Exercised | Result |
|---|---|
| Unit tests | 89 of 89 passed (12 new store tests) |
| Contract test (live API) | 7 of 7 passed |
| `ng build` | Passed, 267.40 kB initial, screens still lazy |
| List, then Next | `GET ?page=1&size=5`, then `?page=2&size=5` |
| Open a quote, then Back | One `GET /api/quotes/6`; rows shown, page 2 refreshed once |
| `?page=99&size=5` | Moved to page 3 |
| Create a quote | `POST` 201, one reload of the list, count 13 to 14 |
| API stopped, then Next | 4 GET attempts (502), message and Retry button |
| API started, Retry | Page 2 loaded |

Unit tests only (not clicked in the browser): loading, empty list, 500, older request cancelled, two creates in a row, failed create, create saved but reload failed, effect not re-run by list changes.

**Bug caught and fixed: the store trusted the shape of `GET /api/quotes`.** The first draft picked success or failure with `response ? succeed : fail(error!)`. I added two tests for a wrong answer and both failed:
- 200 with an empty body: `fail(null)` threw `TypeError: Cannot read properties of null (reading 'message')` and the screen stayed on "Loading quotes...".
- `items` / `totalCount` renamed: status was `loaded` with `items` undefined.

`http.get<QuotePage>()` is only a compile-time promise. The store now checks that `items` is an array and `totalCount` a number, and otherwise shows "The API sent an unexpected answer for the quotes list."

## 4. What breaks if the API changes

- `items` or `totalCount` renamed: the list shows the message above. The contract test fails first.
- `id`, `author` or `text` renamed: **not caught at run time**. Links or text go blank. Only the contract test catches it.
- Cursor paging instead of `page`/`size`: `load()`, the URL parameters and the pager need rewriting.
- `POST` body or its 201 answer changes: the store ignores the answer and reloads, so only a request-body change matters.
- `maxPageSize` lowered below 25: that page-size option gets a 400 and shows the API's message.

## Limits
No screen reader run. The store keeps one page only. Quotes added by other users appear on the next load, not live.
