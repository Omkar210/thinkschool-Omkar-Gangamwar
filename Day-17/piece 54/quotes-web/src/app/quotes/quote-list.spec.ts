import { errorInterceptor } from '../core/error.interceptor';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { QuoteList } from './quote-list';
import { QuotePage } from './quote.models';

function pageOf(page: number, size: number, totalCount: number, count: number): QuotePage {
  const items = Array.from({ length: count }, (_, i) => ({
    id: (page - 1) * size + i + 1,
    author: `Author ${i + 1}`,
    text: `Text ${i + 1}`,
  }));
  return { page, size, totalCount, items };
}

describe('QuoteList', () => {
  let http: HttpTestingController;

  // Goes through the real router, so ?page= reaches the component the same way as in the app.
  async function create(url = '/quotes') {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl(url, QuoteList);
    harness.detectChanges();
    const fixture = harness.fixture;
    return {
      componentInstance: component,
      nativeElement: harness.routeNativeElement!,
      whenStable: () => fixture.whenStable(),
      detectChanges: () => fixture.detectChanges(),
      goTo: (next: string) => harness.navigateByUrl(next),
    };
  }
  // The effect issues the request on the first change detection; match it by page and size.
  function expectRequest(page: number, size: number) {
    return http.expectOne((r) => r.url === '/api/quotes' && r.params.get('page') === `${page}` && r.params.get('size') === `${size}`);
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([errorInterceptor])),
        provideHttpClientTesting(),
        provideRouter(routes, withComponentInputBinding()),
      ], });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('shows loading, then the quotes, with the range computed from the response', async () => {
    const fixture = await create();
    expect(fixture.nativeElement.textContent).toContain('Loading');
    expectRequest(1, 5).flush(pageOf(1, 5, 12, 5));
    await fixture.whenStable();
    const rows = fixture.nativeElement.querySelectorAll('li');
    expect(rows.length).toBe(5);
    expect(fixture.componentInstance.rangeLabel()).toBe('1-5 of 12');
    expect(fixture.componentInstance.totalPages()).toBe(3);
  });

  it('computed values update when page changes, then when page size changes', async () => {
    const fixture = await create();
    const cmp = fixture.componentInstance;
    expectRequest(1, 5).flush(pageOf(1, 5, 12, 5));
    await fixture.whenStable();

    cmp.next();
    await fixture.whenStable();
    expectRequest(2, 5).flush(pageOf(2, 5, 12, 5));
    expect(cmp.rangeLabel()).toBe('6-10 of 12');

    cmp.next();
    await fixture.whenStable();
    expectRequest(3, 5).flush(pageOf(3, 5, 12, 2));
    expect(cmp.rangeLabel()).toBe('11-12 of 12');
    expect(cmp.hasNext()).toBe(false);

    cmp.changePageSize(10);
    await fixture.whenStable();
    expectRequest(1, 10).flush(pageOf(1, 10, 12, 10));
    expect(cmp.page()).toBe(1);
    expect(cmp.totalPages()).toBe(2);
  });

  it('shows the empty state when the API has no quotes', async () => {
    const fixture = await create();
    expectRequest(1, 5).flush(pageOf(1, 5, 0, 0));
    await fixture.whenStable();
    expect(fixture.nativeElement.textContent).toContain('No quotes yet.');
    expect(fixture.componentInstance.rangeLabel()).toBe('No quotes');
    expect(fixture.componentInstance.totalPages()).toBe(1);
  });

  it('shows an error with Retry on 500 and recovers on retry', async () => {
    const fixture = await create();
    expectRequest(1, 5).flush('boom', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('[role=alert]')!.textContent).toContain('500');

    fixture.componentInstance.retry();
    await fixture.whenStable();
    expectRequest(1, 5).flush(pageOf(1, 5, 1, 1));
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelectorAll('li').length).toBe(1);
  });

  it('says the API is unreachable on a network error (status 0)', async () => {
    const fixture = await create();
    expectRequest(1, 5).error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect(fixture.componentInstance.errorMessage()).toContain('Cannot reach the API');
  });

  it('falls back to the last real page when the data shrinks under the current page', async () => {
    const fixture = await create();
    const cmp = fixture.componentInstance;
    expectRequest(1, 5).flush(pageOf(1, 5, 12, 5));
    await fixture.whenStable();
    await fixture.goTo('/quotes?page=3');
    await fixture.whenStable();
    expectRequest(3, 5).flush(pageOf(3, 5, 0, 0)); // all quotes gone
    await fixture.whenStable();
    expect(cmp.page()).toBe(1);
    expectRequest(1, 5).flush(pageOf(1, 5, 0, 0));
    await fixture.whenStable();
    expect(fixture.nativeElement.textContent).toContain('Page 1 of 1');
  });

  it('each row links to /quotes/{id} and keeps the page in the URL', async () => {
    const fixture = await create('/quotes?page=2&size=10');
    expectRequest(2, 10).flush(pageOf(2, 10, 12, 2));
    await fixture.whenStable();
    fixture.detectChanges();
    const link = fixture.nativeElement.querySelector('a.row')!;
    expect(link.getAttribute('href')).toBe('/quotes/11?page=2&size=10');
  });

  it('a bad page or size in the URL falls back to the defaults', async () => {
    const fixture = await create('/quotes?page=abc&size=999');
    expectRequest(1, 5).flush(pageOf(1, 5, 12, 5));
    expect(fixture.componentInstance.page()).toBe(1);
  });

  it('Next puts the new page in the URL', async () => {
    const fixture = await create();
    expectRequest(1, 5).flush(pageOf(1, 5, 12, 5));
    await fixture.whenStable();
    fixture.componentInstance.next();
    await fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/quotes?page=2&size=5');
    expectRequest(2, 5).flush(pageOf(2, 5, 12, 5));
  });

  it('cancels the stale request when the page changes quickly', async () => {
    const fixture = await create();
    const first = expectRequest(1, 5);
    await fixture.goTo('/quotes?page=2');
    await fixture.whenStable();
    expect(first.cancelled).toBe(true);
    expectRequest(2, 5).flush(pageOf(2, 5, 12, 5));
  });
});
