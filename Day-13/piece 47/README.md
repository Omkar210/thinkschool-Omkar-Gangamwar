# Day 13 / piece 47 - Angular 21 signals, zoneless, standalone

App: `quotes-web/` (Angular 21.2, standalone, zoneless, Vitest). Talks to the Week-1 QuotesApi (Day-12/piece 46) `GET /api/quotes`.

Run: `cd quotes-web; npm install; npm start` (dev server proxies `/api` to `http://localhost:5282`, so the API needs no CORS change). Test: `npm test -- --watch=false`. Build: `npm run build`.

## 1. Brief to the agent

> Scaffold an Angular 21 app in `Day-13/piece 47/quotes-web`. Standalone only: no NgModule, no `zone.js`, no `provideZoneChangeDetection`.
> Backend is my Week-1 QuotesApi. Endpoint: `GET /api/quotes?page=1&size=10` (anonymous). Response (camelCase JSON): `{ page, size, totalCount, items: [{ id, author, text }] }`. A bad `page` or `size` returns 400 ValidationProblem (`size` max = `Quotes:MaxPageSize`, default 100).
> Build one standalone component, `QuoteList`, that:
> - holds `page` and `pageSize` as `signal()`s;
> - derives with `computed()`: `totalPages`, `hasNext`, and a `rangeLabel` ("6-10 of 12") from page, pageSize and totalCount;
> - uses `effect()` to fetch when page or pageSize changes, cancelling the previous request;
> - renders the list with `@for (quote of quotes(); track quote.id)`, and uses `@if` for the empty state and `@switch` for loading / error / loaded;
> - uses `inject()`, never constructor injection; `ChangeDetectionStrategy.OnPush`.
> Service: `QuoteService.getPage(page, size)` with `HttpClient` and `HttpParams`. Do not touch the API. Add Vitest specs for: loading, computed updating on each signal, empty list, 500, network error (status 0), stale-request cancel.

## 2. Agent output (verbatim, final state)

**`src/app/quotes/quote.models.ts`**
```ts
// Mirrors QuotesApi/Contracts/QuoteResponse.cs and QuotePageResponse.cs (JSON is camelCase).
export interface Quote {
  id: number;
  author: string;
  text: string;
}

export interface QuotePage {
  page: number;
  size: number;
  totalCount: number;
  items: Quote[];
}
```

**`src/app/quotes/quote.service.ts`**
```ts
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { QuotePage } from './quote.models';

@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);

  // GET /api/quotes?page=1&size=10 (anonymous endpoint in Week-1 API).
  // HttpParams encodes the values, so nothing is glued into the URL by hand.
  getPage(page: number, size: number): Observable<QuotePage> {
    const params = new HttpParams().set('page', page).set('size', size);
    return this.http.get<QuotePage>('/api/quotes', { params });
  }
}
```

**`src/app/quotes/quote-list.ts`**
```ts
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { Quote } from './quote.models';
import { QuoteService } from './quote.service';

type LoadStatus = 'loading' | 'loaded' | 'error';

@Component({
  selector: 'app-quote-list',
  templateUrl: './quote-list.html',
  styleUrl: './quote-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteList {
  private readonly quoteService = inject(QuoteService);

  readonly pageSizeOptions = [5, 10, 25];

  // The two writable signals the user controls.
  readonly page = signal(1);
  readonly pageSize = signal(5);

  // State that comes back from the API.
  readonly quotes = signal<Quote[]>([]);
  readonly totalCount = signal(0);
  readonly status = signal<LoadStatus>('loading');
  readonly errorMessage = signal('');
  private readonly retryCount = signal(0);

  // Derived values. computed() re-runs only when a signal it read changes, and is cached.
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.totalCount() / this.pageSize())));
  readonly hasPrevious = computed(() => this.page() > 1);
  readonly hasNext = computed(() => this.page() < this.totalPages());
  // Derived from BOTH page and pageSize (and totalCount): "6-10 of 23".
  readonly rangeLabel = computed(() => {
    const total = this.totalCount();
    if (total === 0) {
      return 'No quotes';
    }
    const first = (this.page() - 1) * this.pageSize() + 1;
    const last = Math.min(this.page() * this.pageSize(), total);
    return `${first}-${last} of ${total}`;
  });

  constructor() {
    // effect() reads page() and pageSize(), so it re-runs whenever either changes.
    // onCleanup cancels the previous request, so a slow old response cannot overwrite a newer one.
    effect((onCleanup) => {
      const page = this.page();
      const size = this.pageSize();
      this.retryCount();

      this.status.set('loading');
      const subscription = this.quoteService.getPage(page, size).subscribe({
        next: (response) => {
          this.quotes.set(response.items);
          this.totalCount.set(response.totalCount);
          this.status.set('loaded');
          // Data can shrink while we sit on a late page (rows deleted elsewhere).
          // Move back to the last real page; the effect then fetches it.
          if (this.page() > this.totalPages()) {
            this.page.set(this.totalPages());
          }
        },
        error: (error: HttpErrorResponse) => {
          this.errorMessage.set(this.describe(error));
          this.status.set('error');
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }

  previous(): void {
    this.page.update((current) => Math.max(1, current - 1));
  }

  next(): void {
    if (this.hasNext()) {
      this.page.update((current) => current + 1);
    }
  }

  changePageSize(size: number): void {
    // Back to page 1: page 5 of size 5 does not exist when the size becomes 25.
    this.pageSize.set(size);
    this.page.set(1);
  }

  retry(): void {
    // Signals skip equal values, so re-setting page would not re-run the effect. A counter the effect reads does.
    this.retryCount.update((count) => count + 1);
  }

  private describe(error: HttpErrorResponse): string {
    if (error.status === 0) {
      return 'Cannot reach the API. Is QuotesApi running?';
    }
    if (error.status === 400) {
      return 'The API rejected the page or size (400).';
    }
    return `The API returned an error (${error.status}).`;
  }
}
```

**`src/app/quotes/quote-list.html`**
```html
<section class="quotes">
  <h1>Quotes</h1>

  <div class="controls">
    <label>
      Page size
      <select #sizeSelect (change)="changePageSize(+sizeSelect.value)">
        @for (option of pageSizeOptions; track option) {
          <option [value]="option" [selected]="option === pageSize()">{{ option }}</option>
        }
      </select>
    </label>
    <span class="range">{{ rangeLabel() }}</span>
  </div>

  @switch (status()) {
    @case ('loading') {
      <p role="status">Loading quotes...</p>
    }
    @case ('error') {
      <div role="alert" class="error">
        <p>{{ errorMessage() }}</p>
        <button type="button" (click)="retry()">Retry</button>
      </div>
    }
    @case ('loaded') {
      @if (quotes().length === 0) {
        <p>No quotes yet.</p>
      } @else {
        <ul>
          @for (quote of quotes(); track quote.id) {
            <li>
              <blockquote>{{ quote.text }}</blockquote>
              <cite>{{ quote.author }}</cite>
            </li>
          }
        </ul>
      }
    }
  }

  <nav class="pager" aria-label="Pages">
    <button type="button" (click)="previous()" [disabled]="!hasPrevious()">Previous</button>
    <span>Page {{ page() }} of {{ totalPages() }}</span>
    <button type="button" (click)="next()" [disabled]="!hasNext()">Next</button>
  </nav>
</section>
```

**`src/app/app.ts`**
```ts
import { Component } from '@angular/core';
import { QuoteList } from './quotes/quote-list';

@Component({
  selector: 'app-root',
  imports: [QuoteList],
  template: '<app-quote-list />',
})
export class App {}
```

**`src/app/app.config.ts`**
```ts
import { provideHttpClient } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';

// No zone.js and no provideZoneChangeDetection: Angular 21 is zoneless by default.
// Change detection runs when a signal read by a template changes, not after every async event.
export const appConfig: ApplicationConfig = {
  providers: [provideBrowserGlobalErrorListeners(), provideHttpClient()],
};
```

**`proxy.conf.json`**
```json
{
  "/api": { "target": "http://localhost:5282", "secure": false }
}
```

Plus `quote-list.css`, `quote-list.spec.ts` (7 tests) in the same folder.

## 3. Verification log

Evidence from this machine (2026-12-21):

| Check | Result |
|---|---|
| `npm run build` | passed, main bundle 140.90 kB, no warnings |
| `npm test -- --watch=false` | 7 of 7 tests passed |
| First run before Docker was up: browser against a mock of the API contract (Node server on :5282, 12 quotes) | passed, see below |
| Run against the real QuotesApi (SQL Server in Docker, API on :5282, app on :4200 via proxy) | passed. 13 quotes seeded with Postman, UI showed `1-5 of 13` and `Page 1 of 3`, Previous disabled, Next enabled. Later, checked by hand in the real UI: the last page, and the error state (API stopped, error with Retry, recovered after restarting the API). |

States and edges exercised in the browser (zone check: `typeof window.Zone === "undefined"`, so truly zoneless):
- initial: `1-5 of 12`, `Page 1 of 3`, 5 rows.
- Next: `6-10 of 12`, `Page 2 of 3`. Next again: `11-12 of 12`, 2 rows, Next button disabled. Computed values followed `page`.
- page size 5 to 10: `1-10 of 12`, `Page 1 of 2`, 10 rows. Computed values followed `pageSize`, and page reset to 1.
- mock returns 500: alert "The API returned an error (500)." with Retry.
- mock returns empty list: "No quotes yet." and range "No quotes".

**Bugs and wrong assumptions caught (all fixed):**
1. **Wrong tool version.** `npx @angular/cli@latest new` refused to run: latest CLI needs Node 24.15+, this machine has 24.14.1. Pinned the scaffold to `@angular/cli@21`.
2. **Duplicated fetch logic.** The agent's first `retry()` copied the whole subscribe block, and its `page.update(c => c)` is a no-op because signals skip equal values. Replaced with a `retryCount` signal that the effect reads.
3. **"Page 2 of 1" after the data shrank** (found in the browser, not by the first 6 tests): on page 2, then the API returned an empty list, the pager showed an impossible page. Fix: after each response, if `page() > totalPages()` set page to `totalPages()`. Regression test `falls back to the last real page...` added; 7 of 7 pass.
4. Checked and not an issue: `track quote.id` present; no NgModule; `inject()` only; no `zone.js` in `angular.json` polyfills.

**What breaks if the API contract changes** (the TypeScript interfaces in `quote.models.ts` are only compile-time; nothing checks the JSON at runtime):
- `items` renamed (for example to `quotes`): `response.items` is `undefined`, `quotes.set(undefined)`, then `quotes().length` throws inside the template. TypeScript compiles fine.
- `totalCount` renamed: `totalCount.set(undefined)`, ``Math.ceil(NaN)` gives `NaN`, the label shows `undefined`, and `hasNext` is always false, so paging silently stops.
- `author` or `text` renamed: rows render blank, no error at all.
- `id` renamed: `track quote.id` is `undefined` for every row; Angular warns about duplicate keys and re-creates the DOM on each change.
- A bigger `MaxPageSize` change is safe, but a smaller one than 25 makes the size option 25 return 400, which shows the 400 message.
- Endpoint now needs a token: 401 shows the generic "(401)" message, no login flow exists in this app.
- Real fix for all of the above: validate the response (a schema, or a shared generated client from OpenAPI) at the boundary in `QuoteService`.

## 4. What zoneless changes (defence notes)

- Zone.js patched `setTimeout`, promises and events, and re-checked the whole tree after any of them. Zoneless has no patching: change detection is scheduled only by a signal read in a template changing, `markForCheck`, an event listener Angular bound, or `ComponentRef.setInput`.
- So a plain field mutated in a `subscribe` would not update the view; `signal.set()` does. That is why all state here is signals.
- Gains: smaller bundle (no zone.js), clearer stack traces, no extra checks for unrelated timers.
- `effect()` runs in the reactive graph, tracks the signals it reads, and `onCleanup` cancels the previous request, which is the race protection tested in `cancels the stale request`.

## Mentor review questions

1. Why does `retry()` increment a counter instead of re-setting `page`? Signals skip writes of equal values.
2. Why `changePageSize` also sets page to 1? Page 5 of size 5 does not exist at size 25.
3. What does `track quote.id` do? Lets Angular reuse DOM nodes per quote instead of rebuilding the list.
4. Why a dev proxy and not CORS? The API stays unchanged, browser sees same origin.
5. What would you add so a contract change fails loudly? Runtime validation of the response in the service.
