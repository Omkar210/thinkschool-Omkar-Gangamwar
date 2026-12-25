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
