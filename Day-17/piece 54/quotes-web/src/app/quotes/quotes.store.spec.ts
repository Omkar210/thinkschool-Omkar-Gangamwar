import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { effect, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { errorInterceptor } from '../core/error.interceptor';
import { QuotePage } from './quote.models';
import { QuotesStore } from './quotes.store';

function pageOf(page: number, size: number, totalCount: number, count: number): QuotePage {
  const items = Array.from({ length: count }, (_, i) => ({
    id: (page - 1) * size + i + 1,
    author: `Author ${i + 1}`,
    text: `Text ${i + 1}`,
  }));
  return { page, size, totalCount, items };
}

describe('QuotesStore', () => {
  let http: HttpTestingController;
  let store: QuotesStore;

  const expectPage = (page: number): TestRequest =>
    http.expectOne((r) => r.method === 'GET' && r.url === '/api/quotes' && r.params.get('page') === `${page}`);
  const expectPost = (): TestRequest => http.expectOne((r) => r.method === 'POST' && r.url === '/api/quotes');

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([errorInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    store = TestBed.inject(QuotesStore);
  });
  afterEach(() => http.verify());

  it('goes idle -> loading -> loaded', () => {
    expect(store.status()).toBe('idle');
    store.load(1, 5);
    expect(store.status()).toBe('loading');
    expectPage(1).flush(pageOf(1, 5, 12, 5));
    expect(store.status()).toBe('loaded');
    expect(store.quotes().length).toBe(5);
    expect(store.totalCount()).toBe(12);
    expect(store.isEmpty()).toBe(false);
  });

  it('is empty only after the API answered with no rows', () => {
    store.load(1, 5);
    expect(store.isEmpty()).toBe(false);
    expectPage(1).flush(pageOf(1, 5, 0, 0));
    expect(store.isEmpty()).toBe(true);
  });

  it('shows the error, and still works on the next load', () => {
    store.load(1, 5);
    expectPage(1).flush(null, { status: 500, statusText: 'Server Error' });
    expect(store.status()).toBe('error');
    expect(store.errorMessage()).toContain('500');

    store.reload();
    expectPage(1).flush(pageOf(1, 5, 12, 5));
    expect(store.status()).toBe('loaded');
    expect(store.errorMessage()).toBe('');
  });

  it('cancels the older request when the page changes, and never shows old rows under the new page', () => {
    store.load(1, 5);
    expectPage(1).flush(pageOf(1, 5, 12, 5));
    store.load(2, 5);
    expect(store.quotes()).toEqual([]);
    const second = expectPage(2);
    store.load(3, 5);
    expect(second.cancelled).toBe(true);
    expectPage(3).flush(pageOf(3, 5, 12, 2));
    expect(store.quotes().map((q) => q.id)).toEqual([11, 12]);
  });

  it('keeps the rows while the same page is refreshed', () => {
    store.load(1, 5);
    expectPage(1).flush(pageOf(1, 5, 12, 5));
    store.load(1, 5);
    expect(store.status()).toBe('loaded');
    expect(store.quotes().length).toBe(5);
    expectPage(1).flush(pageOf(1, 5, 13, 5));
    expect(store.totalCount()).toBe(13);
  });

  it('reloads the current page after a create', () => {
    store.load(1, 5);
    expectPage(1).flush(pageOf(1, 5, 4, 4));
    store.create('A', 'T').subscribe();
    expectPost().flush({ id: 5, author: 'A', text: 'T' }, { status: 201, statusText: 'Created' });
    expectPage(1).flush(pageOf(1, 5, 5, 5));
    expect(store.totalCount()).toBe(5);
  });

  it('with two creates in a row, only the newest reload wins', () => {
    store.load(1, 5);
    expectPage(1).flush(pageOf(1, 5, 4, 4));
    store.create('A', 'one').subscribe();
    store.create('A', 'two').subscribe();
    const [first, second] = http.match((r) => r.method === 'POST');
    first.flush({ id: 5, author: 'A', text: 'one' });
    const olderReload = expectPage(1);
    second.flush({ id: 6, author: 'A', text: 'two' });
    expect(olderReload.cancelled).toBe(true);
    expectPage(1).flush(pageOf(1, 5, 6, 5));
    expect(store.totalCount()).toBe(6);
  });

  it('does not reload when the create fails, and the caller gets the field errors', () => {
    store.load(1, 5);
    expectPage(1).flush(pageOf(1, 5, 4, 4));
    let status = 0;
    store.create('', 'T').subscribe({ error: (e) => (status = e.status) });
    expectPost().flush({ errors: { author: ['Author is required.'] } }, { status: 400, statusText: 'Bad Request' });
    expect(status).toBe(400);
    expect(store.totalCount()).toBe(4); // http.verify() also proves no GET was sent
  });

  it('reports a saved quote as saved even if the reload afterwards fails', () => {
    store.load(1, 5);
    expectPage(1).flush(pageOf(1, 5, 4, 4));
    let saved = false;
    store.create('A', 'T').subscribe(() => (saved = true));
    expectPost().flush({ id: 5, author: 'A', text: 'T' });
    expectPage(1).flush(null, { status: 500, statusText: 'Server Error' });
    expect(saved).toBe(true);
    expect(store.status()).toBe('error');
  });

  it('does not make the calling effect depend on the list state', () => {
    const page = signal(1);
    let runs = 0;
    TestBed.runInInjectionContext(() =>
      effect(() => {
        runs++;
        store.load(page(), 5);
        store.cachedQuote(1);
      }),
    );
    TestBed.tick();
    expectPage(1).flush(pageOf(1, 5, 12, 5));
    TestBed.tick();
    expect(runs).toBe(1);
  });

  // GET /api/quotes must answer { page, size, totalCount, items }. These are the ways it could not.
  it('shows an error, not an endless spinner, when the API answers 200 with no body', () => {
    store.load(1, 5);
    expectPage(1).flush(null);
    expect(store.status()).toBe('error');
  });

  it('shows an error when "items" or "totalCount" is renamed', () => {
    store.load(1, 5);
    expectPage(1).flush({ page: 1, size: 5, total: 12, data: [] });
    expect(store.status()).toBe('error');
    expect(store.quotes()).toEqual([]);
  });
});
