import { errorInterceptor } from '../core/error.interceptor';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { QuoteDetail } from './quote-detail';
import { Quote } from './quote.models';
import { QuoteService } from './quote.service';

const quote = (id: number): Quote => ({ id, author: `Author ${id}`, text: `Text ${id}` });

describe('QuoteDetail', () => {
  let http: HttpTestingController;

  function create(id: number) {
    const fixture = TestBed.createComponent(QuoteDetail);
    fixture.componentRef.setInput('id', `${id}`);
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([errorInterceptor])), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('shows loading, then the quote from GET /api/quotes/{id}', async () => {
    const fixture = create(7);
    expect(fixture.nativeElement.textContent).toContain('Loading quote');
    http.expectOne('/api/quotes/7').flush(quote(7));
    await fixture.whenStable();
    expect(fixture.nativeElement.textContent).toContain('Quote #7');
    expect(fixture.nativeElement.textContent).toContain('Author 7');
  });

  it('shows a clear message on 404 (quote deleted)', async () => {
    const fixture = create(99);
    http.expectOne('/api/quotes/99').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('[role=alert]').textContent).toContain('does not exist');
    expect(fixture.componentInstance.quote()).toBeNull();
  });

  it('shows an error on 500 and on a network failure', async () => {
    const fixture = create(1);
    http.expectOne('/api/quotes/1').flush('boom', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    expect(fixture.componentInstance.errorMessage()).toContain('500');

    fixture.componentRef.setInput('id', '2');
    await fixture.whenStable();
    http.expectOne('/api/quotes/2').error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect(fixture.componentInstance.errorMessage()).toContain('Cannot reach the API');
  });

  it('race: switching id cancels the old request, so a late answer cannot win', async () => {
    const fixture = create(3);
    const first = http.expectOne('/api/quotes/3');
    fixture.componentRef.setInput('id', '7');
    await fixture.whenStable();
    expect(first.cancelled).toBe(true);
    http.expectOne('/api/quotes/7').flush(quote(7));
    await fixture.whenStable();
    expect(fixture.componentInstance.quote()?.id).toBe(7);
  });

  it('clears the old quote while the next one loads (no stale text under a new id)', async () => {
    const fixture = create(3);
    http.expectOne('/api/quotes/3').flush(quote(3));
    await fixture.whenStable();
    fixture.componentRef.setInput('id', '4');
    await fixture.whenStable();
    expect(fixture.componentInstance.quote()).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Loading quote');
    http.expectOne('/api/quotes/4').flush(quote(4));
  });

  it('sends no request for an id that cannot exist', async () => {
    const fixture = create(1);
    http.expectOne('/api/quotes/1').flush(quote(1));
    for (const bad of ['abc', '0', '-3', '1.5', '1e3', '2147483648', '']) {
      fixture.componentRef.setInput('id', bad);
      await fixture.whenStable();
      expect(fixture.componentInstance.errorMessage()).toBe('That is not a valid quote id.');
      expect(fixture.componentInstance.quote()).toBeNull();
    }
    // http.verify() in afterEach fails if any of those sent a request.
  });

  describe('after the list has loaded', () => {
    beforeEach(() => {
      TestBed.inject(QuoteService).getPage(1, 5).subscribe();
      http.expectOne((r) => r.url === '/api/quotes').flush({ page: 1, size: 5, totalCount: 1, items: [quote(5)] });
    });

    it('shows the row at once (the view transition needs it), then the API answer', async () => {
      const fixture = create(5);
      expect(fixture.nativeElement.textContent).toContain('Text 5');
      http.expectOne('/api/quotes/5').flush({ id: 5, author: 'Author 5', text: 'Edited' });
      await fixture.whenStable();
      expect(fixture.nativeElement.textContent).toContain('Edited');
    });

    it('removes the preview when the API says the quote is gone', async () => {
      const fixture = create(5);
      http.expectOne('/api/quotes/5').flush(null, { status: 404, statusText: 'Not Found' });
      await fixture.whenStable();
      expect(fixture.nativeElement.textContent).not.toContain('Text 5');
      expect(fixture.nativeElement.textContent).toContain('does not exist');
    });
  });
});
