import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { ApiError } from './api-error';
import { appInterceptors } from './interceptors';

describe('HTTP interceptors (the real chain)', () => {
  let client: HttpClient;
  let http: HttpTestingController;
  let failure: ApiError | undefined;
  let result: unknown;

  beforeEach(() => {
    vi.useFakeTimers();
    failure = undefined;
    result = undefined;
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors(appInterceptors)), provideHttpClientTesting()],
    });
    client = TestBed.inject(HttpClient);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  const get = (url = '/api/quotes') =>
    client.get(url).subscribe({ next: (value) => (result = value), error: (error) => (failure = error) });
  const post = () =>
    client.post('/api/quotes', {}).subscribe({ error: (error) => (failure = error) });
  const fail = (status: number, body: string | object | null = null) =>
    http.expectOne('/api/quotes').flush(body, { status, statusText: 'x' });

  function signIn(): void {
    TestBed.inject(AuthService).login('a@b.c', 'pw').subscribe();
    const login = http.expectOne('/api/auth/login');
    expect(login.request.headers.has('Authorization')).toBe(false);
    login.flush({ access_token: 'T', refresh_token: 'R', expires_in: 900 });
  }

  it('adds the bearer token to API calls once signed in, never to other hosts', () => {
    signIn();
    get();
    expect(http.expectOne('/api/quotes').request.headers.get('Authorization')).toBe('Bearer T');
    client.get('https://other.example/api/quotes').subscribe();
    expect(http.expectOne('https://other.example/api/quotes').request.headers.has('Authorization')).toBe(false);
  });

  it('retries a GET after 300, 600 and 1200 ms, then gives one ApiError', () => {
    get();
    for (const delay of [300, 600, 1200]) {
      fail(503);
      vi.advanceTimersByTime(delay - 1);
      http.expectNone('/api/quotes'); // not too early
      vi.advanceTimersByTime(1);
    }
    expect(failure).toBeUndefined();
    fail(503);
    expect(failure).toBeInstanceOf(ApiError);
    expect(failure!.status).toBe(503);
  });

  it('a retry that succeeds hides the earlier failure', () => {
    get();
    http.expectOne('/api/quotes').error(new ProgressEvent('error'));
    vi.advanceTimersByTime(300);
    http.expectOne('/api/quotes').flush([1]);
    expect(result).toEqual([1]);
    expect(failure).toBeUndefined();
  });

  it.each([400, 401, 404, 500])('does not retry a GET that fails with %i', (status) => {
    get();
    fail(status);
    vi.advanceTimersByTime(5000);
    expect(failure!.status).toBe(status);
  });

  it('never retries a POST', () => {
    post();
    fail(503);
    vi.advanceTimersByTime(5000);
    expect(failure!.status).toBe(503);
  });

  it('maps a ValidationProblemDetails: field errors kept, message is friendly', () => {
    post();
    fail(400, {
      title: 'One or more validation errors occurred.',
      status: 400,
      errors: { author: ['Author is required.'], text: ['Quote text is required.'] },
    });
    expect(failure!.fieldErrors).toEqual({ author: ['Author is required.'], text: ['Quote text is required.'] });
    expect(failure!.message).toBe('Author is required. Quote text is required.');
  });

  it('maps a ProblemDetails without errors to a friendly message and keeps the traceId', () => {
    get();
    fail(400, { title: 'The request could not be read.', detail: 'developer text', traceId: 'abc' });
    expect(failure!.message).toBe('The API rejected the request (400).');
    expect(failure!.traceId).toBe('abc');
  });

  it.each([
    [502, 'Cannot reach the API'],
    [401, 'session expired'],
    [403, 'not allowed'],
    [404, 'does not exist'],
  ])('maps a %i with an empty body', (status, text) => {
    post();
    fail(status);
    expect(failure!.message).toContain(text);
    expect(failure!.fieldErrors).toEqual({});
  });
});
