# Day 13 / piece 48 - quotes list + detail from a spec (signals)

Builds on piece 47 (copied, piece 47 untouched). App: `quotes-web/`. Run: `cd quotes-web; npm install; npm start` (needs QuotesApi on :5282). Test: `npm test -- --watch=false`.

## 1. Brief to the agent

> In `quotes-web` (Angular 21, standalone, zoneless), add a quote DETAIL to the existing quotes list. Real Week-1 API (QuotesApi):
> - list: `GET /api/quotes?page&size` returns `{ page, size, totalCount, items: [{ id, author, text }] }`
> - detail: `GET /api/quotes/{id}` returns `{ id, author, text }`, or **404** when the id does not exist
> Rules: a `QuoteDetail` component with `input.required<number>()` for the id, `signal()` for `quote`, `status` (loading / loaded / error) and `errorMessage`. `inject()` for `QuoteService`, never constructor injection. Model typed with the existing `Quote` interface: no `any`, no non-null `!` assertions. Clicking a list row opens the detail; Close hides it. If the user clicks another row while the first request is in flight, the old request must be cancelled so a late answer cannot overwrite the new one. Do not guess ids from row position: use `quote.id`. Add Vitest specs for loading, loaded, 404, 500, network error, the race, and the list-to-detail click.

## 2. Agent output (verbatim, final state)

**`quote.models.ts`**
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

**`quote.service.ts`**
```ts
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Quote, QuotePage } from './quote.models';

@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);

  // GET /api/quotes?page=1&size=10 (anonymous endpoint in Week-1 API).
  // HttpParams encodes the values, so nothing is glued into the URL by hand.
  getPage(page: number, size: number): Observable<QuotePage> {
    const params = new HttpParams().set('page', page).set('size', size);
    return this.http.get<QuotePage>('/api/quotes', { params });
  }

  // GET /api/quotes/{id}: 200 with { id, author, text }, or 404 when the id does not exist.
  getById(id: number): Observable<Quote> {
    return this.http.get<Quote>(`/api/quotes/${id}`);
  }
}
```

**`http-error-message.ts`**
```ts
import { HttpErrorResponse } from '@angular/common/http';

// One place for the text shown to the user, so list and detail cannot drift apart.
export function describeHttpError(error: HttpErrorResponse): string {
  switch (error.status) {
    case 0:
      return 'Cannot reach the API. Is QuotesApi running?';
    case 400:
      return 'The API rejected the request (400).';
    case 404:
      return 'That quote does not exist (404). It may have been deleted.';
    default:
      return `The API returned an error (${error.status}).`;
  }
}
```

**`quote-detail.ts`**
```ts
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, effect, inject, input, output, signal } from '@angular/core';
import { describeHttpError } from './http-error-message';
import { Quote } from './quote.models';
import { QuoteService } from './quote.service';

type DetailStatus = 'loading' | 'loaded' | 'error';

@Component({
  selector: 'app-quote-detail',
  templateUrl: './quote-detail.html',
  styleUrl: './quote-detail.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteDetail {
  private readonly quoteService = inject(QuoteService);

  // Signal input: the parent passes the id of the selected quote.
  readonly id = input.required<number>();
  readonly closed = output<void>();

  readonly quote = signal<Quote | null>(null);
  readonly status = signal<DetailStatus>('loading');
  readonly errorMessage = signal('');

  constructor() {
    // Re-runs whenever id() changes. The cleanup cancels the previous request, so if the user
    // clicks quote 3 and then quote 7 quickly, a late answer for 3 can never replace 7.
    effect((onCleanup) => {
      const id = this.id();
      this.status.set('loading');
      this.quote.set(null);

      const subscription = this.quoteService.getById(id).subscribe({
        next: (quote) => {
          this.quote.set(quote);
          this.status.set('loaded');
        },
        error: (error: HttpErrorResponse) => {
          this.errorMessage.set(describeHttpError(error));
          this.status.set('error');
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }
}
```

**`quote-detail.html`**
```html
<aside class="detail" aria-label="Quote detail">
  <button type="button" class="close" (click)="closed.emit()">Close</button>

  @switch (status()) {
    @case ('loading') {
      <p role="status">Loading quote...</p>
    }
    @case ('error') {
      <p role="alert" class="error">{{ errorMessage() }}</p>
    }
    @case ('loaded') {
      @if (quote(); as q) {
        <h2>Quote #{{ q.id }}</h2>
        <blockquote>{{ q.text }}</blockquote>
        <p>by <cite>{{ q.author }}</cite></p>
      }
    }
  }
</aside>
```

**`quote-list.ts`**
```ts
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { Quote } from './quote.models';
import { describeHttpError } from './http-error-message';
import { QuoteDetail } from './quote-detail';
import { QuoteService } from './quote.service';

type LoadStatus = 'loading' | 'loaded' | 'error';

@Component({
  selector: 'app-quote-list',
  imports: [QuoteDetail],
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
  // The quote whose detail is open. null = nothing selected.
  readonly selectedId = signal<number | null>(null);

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
          this.errorMessage.set(describeHttpError(error));
          this.status.set('error');
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }

  select(id: number): void {
    this.selectedId.set(id);
  }

  closeDetail(): void {
    this.selectedId.set(null);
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
}
```

**`quote-list.html`**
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
              <button type="button" class="row" (click)="select(quote.id)" [attr.aria-pressed]="quote.id === selectedId()">
                <blockquote>{{ quote.text }}</blockquote>
                <cite>{{ quote.author }}</cite>
              </button>
            </li>
          }
        </ul>
      }
    }
  }

  @let openId = selectedId();
  @if (openId !== null) {
    <app-quote-detail [id]="openId" (closed)="closeDetail()" />
  }

  <nav class="pager" aria-label="Pages">
    <button type="button" (click)="previous()" [disabled]="!hasPrevious()">Previous</button>
    <span>Page {{ page() }} of {{ totalPages() }}</span>
    <button type="button" (click)="next()" [disabled]="!hasNext()">Next</button>
  </nav>
</section>
```

Plus `quote-detail.css`, `quote-list.css` additions, `quote-detail.spec.ts` (6 tests), `quote-list.spec.ts` (+1 test).

## 3. Verification log

| Check | Result |
|---|---|
| `ng build` | passed, no errors or warnings |
| `ng test --watch=false` | 14 of 14 passed (7 from piece 47 + 7 new) |
| `grep` for `: any`, `as any`, `<any>` in `src` | no matches |
| Browser against the **real** QuotesApi (SQL Server in Docker, 13 quotes) | passed, details below |

States and edges exercised:
- **loading**: unit test checks "Loading quote..." before the response; in the browser the detail showed "Loading quote..." while the delayed request was pending.
- **loaded**: real API, clicked the 2nd row: `Quote #3`, text and author matched the row. Ids are NOT contiguous (row 2 is id 3, because id 2 was removed), so the component uses `quote.id` and never row position.
- **error**: unit tests for 500 and for network failure (status 0, "Cannot reach the API"). Real `GET /api/quotes/99999` returned 404 with curl.
- **404 / "empty"**: unit test shows "That quote does not exist (404). It may have been deleted." and `quote()` stays `null`. Checked by hand in the real UI afterwards: opened a detail, deleted that id in Postman (`DELETE /api/quotes/{id}`), and the 404 message showed. Same by hand for the error state (API stopped) and the last page.
- **stale-response race**: unit test (`first.cancelled === true`). In the real browser I delayed the first detail request by 1500 ms (patched `XMLHttpRequest.send`), clicked row 3, then row 4 within 100 ms. Final detail was `Quote #5`, matching row 4's text; the delayed request never overwrote it.
- **stale text under a new id**: unit test checks `quote()` is `null` and "Loading" shows while the next id loads.

**Things the agent got wrong, caught reading its own diff, fixed:**
1. **Non-null assertion.** First draft had `[id]="selectedId()!"`, which silently hides the `null` case and breaks my "no `!`" rule. Replaced with `@let openId = selectedId(); @if (openId !== null)`, so the compiler narrows the type. (`@if (selectedId(); as id)` would also compile but treats id 0 as "nothing selected".)
2. **Duplicated error text.** The first draft copied list's `describe()` into the detail component, with no 404 case, so a deleted quote would say "The API returned an error (404)". Moved to one `describeHttpError()` with a 404 message, used by both.
3. **Stale quote under a new id.** First draft kept the previous `quote` while the next one loaded, so quote 3's text sat under "Loading" for quote 4. The effect now sets `quote` to `null` first; test added.
4. **My own process slip:** I copied piece 47 with a clumsy command that rewrote line endings in piece 47 and left a stray CLI analytics id in `angular.json`. I restored piece 47 from git (`git checkout -- "Day-13/piece 47"`) and used the committed `angular.json` for piece 48. Piece 47 has no changes in this commit.

**What breaks if the Week-1 contract changes** (types are compile-time only, nothing validates the JSON at runtime):
- `GET /api/quotes/{id}` renamed fields (`text`, `author`): detail renders blank text with no error.
- `id` renamed: `Quote #undefined`, and the highlight `quote.id === selectedId()` never matches. List `track quote.id` also breaks.
- Detail route changes (for example `/api/quotes/{id}` becomes `/api/quote/{id}`): every detail shows the 404 message, and the list still works.
- 404 changes to 200 with `null` or to 204: `quote.set(null)` with status `loaded`, so the panel is empty with no message.
- Ids become strings (GUIDs): `input.required<number>()` and `QuoteService.getById(id: number)` no longer match; wrong at runtime but not caught by the build, because the JSON is not checked.
- Endpoint starts to need a token: 401 shows "The API returned an error (401)"; there is no login flow in this app.
- Fix for all of these: validate the response in `QuoteService` (a schema, or a client generated from the OpenAPI spec).

## Mentor review questions

1. Why does the detail effect set `quote` to `null` first? So old text never shows under a new id.
2. What cancels the stale request? `onCleanup(() => subscription.unsubscribe())`; the HttpClient aborts the XHR.
3. Why `input.required` and not `@Input()`? Signal input: reading `id()` inside the effect makes the effect re-run when the parent changes it.
4. Why is the 404 message shared? One function, one text, no drift between list and detail.
5. Why not `selectedId()!`? A non-null assertion switches the compiler check off. `@let` plus `@if` proves it.
