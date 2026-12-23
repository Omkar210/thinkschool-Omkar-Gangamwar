# Day 15 / piece 51 - HttpClient + interceptors

Copy of Day-14/piece 50 (untouched), wired with functional interceptors against the real Week-1 API (`Day-12/piece 46`).
Run: `cd quotes-web; npm install; npm start` (API on :5282). Tests: `npm test -- --watch=false`.
Contract test (live API, creates one quote, use a disposable database): `CONTRACT_EMAIL=... CONTRACT_PASSWORD=... npm run test:contract`.

## 1. Brief to the agent

> First write a characterization test against the running QuotesApi and get it green before any UI change: `GET /api/quotes?page=N&size=N` returns `{ page, size, totalCount, items: [{ id, author, text }] }`; `POST /api/quotes` `{ author, text }` returns 201; a 4xx returns ProblemDetails / ValidationProblemDetails. Record what the API really does, not what we expect. Then wire HttpClient with functional interceptors: bearer token; retry with backoff for idempotent GETs only; map ProblemDetails to one typed app error with a friendly message. `inject()` only, no `any`. Show loading, error, empty and 4xx states.

## 2. Agent output

**`contract/quotes-api.contract.spec.ts`**
```ts
// Characterization test: records what the Week-1 QuotesApi (Day-12/piece 46) really sends.
// The Angular code is written against these facts. If the API changes one, this turns red.
//
// Run (API on :5282): CONTRACT_EMAIL=... CONTRACT_PASSWORD=... npm run test:contract
// The signed-in tests create one quote, so point the API at a disposable database.
import { beforeAll, describe, expect, it } from 'vitest';

const API = process.env['QUOTES_API_URL'] ?? 'http://localhost:5282';
const EMAIL = process.env['CONTRACT_EMAIL'];
const PASSWORD = process.env['CONTRACT_PASSWORD'];
const VALIDATION_TITLE = 'One or more validation errors occurred.';

describe('anonymous reads', () => {
  it('GET /api/quotes?page=N&size=N returns { page, size, totalCount, items }', async () => {
    const response = await fetch(`${API}/api/quotes?page=1&size=2`);
    const body = await response.json();

    expect(response.status).toBe(200);
    expect(response.headers.get('content-type')).toContain('application/json');
    expect(Object.keys(body).sort()).toEqual(['items', 'page', 'size', 'totalCount']);
    expect(body).toMatchObject({ page: 1, size: 2 });
    expect(Array.isArray(body.items)).toBe(true);
  });

  it('a bad page and size is a 400 ValidationProblemDetails keyed by parameter', async () => {
    const response = await fetch(`${API}/api/quotes?page=0&size=101`);
    const body = await response.json();

    expect(response.status).toBe(400);
    expect(response.headers.get('content-type')).toContain('application/problem+json');
    expect(body).toMatchObject({
      title: VALIDATION_TITLE,
      status: 400,
      errors: {
        page: ['Page must be at least 1.'],
        size: ['Size must be between 1 and 100.'],
      },
    });
  });

  it('a value that cannot be bound is a 400 ProblemDetails with NO errors object', async () => {
    const response = await fetch(`${API}/api/quotes?page=abc`);
    const body = await response.json();

    expect(response.status).toBe(400);
    expect(body.title).toBe('The request could not be read.');
    expect(body.errors).toBeUndefined();
  });

  it('a missing quote is a 404 with an EMPTY body', async () => {
    const response = await fetch(`${API}/api/quotes/999999`);

    expect(response.status).toBe(404);
    expect(await response.text()).toBe('');
  });

  it('creating without a token is a 401 with an EMPTY body', async () => {
    const response = await fetch(`${API}/api/quotes`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ author: 'Ada', text: 'Hello' }),
    });

    expect(response.status).toBe(401);
    expect(await response.text()).toBe('');
  });
});

describe.skipIf(!EMAIL || !PASSWORD)('signed in', () => {
  let token = '';

  const post = (body: unknown) =>
    fetch(`${API}/api/quotes`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
      body: JSON.stringify(body),
    });

  beforeAll(async () => {
    const response = await fetch(`${API}/api/auth/login`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email: EMAIL, password: PASSWORD }),
    });
    expect(response.status).toBe(200);
    token = (await response.json()).access_token;
    expect(token).toBeTruthy();
  });

  it('POST returns 201 with { id, author, text }, trimmed, and the list returns that shape', async () => {
    const response = await post({ author: '  Ada  ', text: '  Contract quote  ' });
    const created = await response.json();

    expect(response.status).toBe(201);
    expect(Object.keys(created).sort()).toEqual(['author', 'id', 'text']);
    expect(created).toMatchObject({ author: 'Ada', text: 'Contract quote' });
    expect(response.headers.get('location')).toBe(`/api/quotes/${created.id}`);

    const page = await (await fetch(`${API}/api/quotes?page=1&size=100`)).json();
    expect(page.items.length).toBeGreaterThan(0);
    expect(Object.keys(page.items[0]).sort()).toEqual(['author', 'id', 'text']);
  });

  it('empty and unknown fields are a 400 keyed "author" and "text"', async () => {
    const response = await post({ authorName: 'Ada', body: 'Hello' });
    const body = await response.json();

    expect(response.status).toBe(400);
    expect(body).toMatchObject({
      title: VALIDATION_TITLE,
      errors: { author: ['Author is required.'], text: ['Quote text is required.'] },
    });
  });
});
```

**`src/app/auth/auth.interceptor.ts`**
```ts
import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { AuthService } from './auth.service';

// Adds "Authorization: Bearer <token>" to API calls, except the auth endpoints themselves.
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const token = inject(AuthService).token();
  if (token === null || !request.url.startsWith('/api/') || request.url.startsWith('/api/auth/')) {
    return next(request);
  }
  return next(request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
};
```

**`src/app/core/retry.interceptor.ts`**
```ts
import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { retry, throwError, timer } from 'rxjs';

export const MAX_RETRIES = 3;
export const BASE_DELAY_MS = 300; // waits 300, 600, 1200 ms

// Failures that can go away by themselves: no response, timeout, too many requests, gateway
// problems. A 4xx or a 500 would fail the same way again, so they are not retried.
const TRANSIENT_STATUSES = [0, 408, 429, 502, 503, 504];

export const retryInterceptor: HttpInterceptorFn = (request, next) => {
  // Only GET. Repeating a POST could create the same quote twice: the server may have saved
  // it even though the answer never arrived.
  if (request.method !== 'GET') {
    return next(request);
  }
  return next(request).pipe(
    retry({
      count: MAX_RETRIES,
      delay: (error: unknown, attempt: number) =>
        error instanceof HttpErrorResponse && TRANSIENT_STATUSES.includes(error.status)
          ? timer(BASE_DELAY_MS * 2 ** (attempt - 1))
          : throwError(() => error),
    }),
  );
};
```

**`src/app/core/error.interceptor.ts`**
```ts
import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError } from 'rxjs';
import { toApiError } from './api-error';

// Turns every HttpErrorResponse into an ApiError, so components handle one typed error.
export const errorInterceptor: HttpInterceptorFn = (request, next) =>
  next(request).pipe(
    catchError((error: unknown) =>
      throwError(() => (error instanceof HttpErrorResponse ? toApiError(error) : error)),
    ),
  );
```

**`src/app/core/api-error.ts`**
```ts
import { HttpErrorResponse } from '@angular/common/http';

/** Every failed API call reaches the components as this type (see error.interceptor.ts). */
export class ApiError extends Error {
  constructor(
    /** HTTP status; 0 when no response arrived at all. */
    readonly status: number,
    /** Safe to show to the user. */
    message: string,
    /** The "errors" object of a ValidationProblemDetails, or empty. */
    readonly fieldErrors: Record<string, string[]> = {},
    /** Present on some API problems; useful when reporting a bug. */
    readonly traceId?: string,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

// The fields of ProblemDetails / ValidationProblemDetails that this app reads.
interface ProblemDetails {
  title?: string;
  errors?: Record<string, string[]>;
  traceId?: string;
}

export function toApiError(response: HttpErrorResponse): ApiError {
  // QuotesApi sends ProblemDetails for 400 and 500 but an EMPTY body for 401, 403 and 404,
  // and a proxy can answer with plain text. So the body is never assumed to be there.
  const problem: ProblemDetails =
    typeof response.error === 'object' && response.error !== null ? response.error : {};
  const fieldErrors = problem.errors ?? {};
  return new ApiError(response.status, describe(response.status, problem), fieldErrors, problem.traceId);
}

function describe(status: number, problem: ProblemDetails): string {
  switch (status) {
    case 0:
    case 502:
    case 503:
    case 504:
      return 'Cannot reach the API. Is QuotesApi running?';
    case 400: {
      const messages = Object.values(problem.errors ?? {}).flat().join(' ');
      // "detail" is skipped on purpose: the API's text is written for developers
      // ("Check that the body is valid JSON"), even for a bad query parameter.
      return messages || 'The API rejected the request (400).';
    }
    case 401:
      return 'Your session expired. Reload the page and sign in again.';
    case 403:
      return 'Your account is not allowed to do that (403).';
    case 404:
      return 'That quote does not exist (404). It may have been deleted.';
    default:
      return `The API returned an error (${status}).`;
  }
}
```

**`src/app/core/interceptors.ts`**
```ts
import { HttpInterceptorFn } from '@angular/common/http';
import { authInterceptor } from '../auth/auth.interceptor';
import { errorInterceptor } from './error.interceptor';
import { retryInterceptor } from './retry.interceptor';

// Order matters. Requests go left to right, responses come back right to left:
// errorInterceptor is first so it maps only the FINAL failure; retryInterceptor sits inside it
// so it still sees the raw HttpErrorResponse.
export const appInterceptors: HttpInterceptorFn[] = [errorInterceptor, retryInterceptor, authInterceptor];
```

**`proxy.conf.mjs`**
```js
// Dev-server proxy to the Week-1 API.
export default {
  '/api': {
    target: 'http://localhost:5282',
    secure: false,
    // Left alone, the dev server answers 500 when the API is not running, which looks like a
    // bug inside the API and is (correctly) not retried. A real gateway answers 502.
    configure: (proxy) => {
      proxy.on('error', (_error, _request, response) => {
        if (!response.headersSent) {
          response.writeHead(502).end();
        }
      });
    },
  },
};
```

## 3. Verification log

- **Contract test: 7 of 7 green against the real API**, before any app code changed. Database: throwaway SQL Server container.
- What the real API does:

| Request | Result |
|---|---|
| `GET /api/quotes?page=1&size=2` | 200 `{ page, size, totalCount, items }` |
| `?page=0&size=101` | 400 ValidationProblemDetails, `errors.page`, `errors.size` |
| `?page=abc` | 400 ProblemDetails, **no `errors`** |
| `GET /api/quotes/999999` | 404, **empty body** |
| `POST /api/quotes` without token | 401, **empty body** |
| `POST` with `{ authorName, body }` | 400, `errors.author`, `errors.text` |

- `ng build` passed. `ng test`: 68 of 68 passed. No `any`.
- **Browser against the real API:** sign-in (wrong password shows "Invalid email or password."), create, list reload; real 400 "Page must be at least 1."; real 404 message; real 401 "session expired" with typed text kept; empty state "No quotes yet."
- **API switched off:** loading, then 4 GETs (waits about 300, 600, 1200 ms), then "Cannot reach the API" with Retry. Retry worked after the API came back. axe: 0 violations in that state.
- **Not done:** no screen reader run.

**Wrong assumption caught and fixed:** the agent assumed an API that is off gives status 0. Through the dev proxy it gives **500**, so the GET was never retried and the user read "The API returned an error (500)". `proxy.conf.mjs` now answers 502, as a real gateway does, and 502/503/504 share the "Cannot reach" message. 500 is still not retried: it means a bug in the API.

**Not built:** PATCH. QuotesApi has no PATCH endpoint, so there is nothing real to wire it to.

## What breaks if the contract changes

- `items` or `totalCount` renamed: the list breaks. The contract test goes red first.
- `author` / `text` renamed: rows render blank, create is 400 and the message shows above the form.
- `errors` renamed or reshaped: every 400 shows "The API rejected the request (400)".
- 404 starts returning a body: no effect, the message is chosen by status.
- Token scheme changes: every create is 401.
- The contract test only catches changes when somebody runs it. CI does not run it.

## Folder by folder

| Folder / file | What is in it |
|---|---|
| `quotes-web/contract/` | Live test that records the real API behaviour. Outside `src`, so `ng test` needs no server. |
| `quotes-web/src/app/core/` | HTTP plumbing used by every feature: `ApiError`, the error and retry interceptors, their order, and tests. |
| `quotes-web/src/app/auth/` | Sign-in form, token held in memory, interceptor that adds the `Authorization` header. |
| `quotes-web/src/app/quotes/` | The feature: list with paging, detail, two create forms, the service that calls the API, models, limits, tests. |
| `quotes-web/src/app/app.ts`, `app.config.ts` | Root component, and the place where `HttpClient` gets the interceptors. |
| `quotes-web/src/` | Entry point (`main.ts`), `index.html`, global styles. |
| `quotes-web/public/` | Static files copied as they are. |
| `quotes-web/proxy.conf.mjs` | Sends `/api` from the dev server to :5282, so the browser needs no CORS. |
| `quotes-web/angular.json`, `package.json`, `tsconfig*.json`, `vitest.contract.config.mjs` | Build, test and compiler settings. |

## Mentor review questions
1. Why is the error interceptor first? Responses travel back in reverse order, so it sees only the final failure and the retry interceptor still sees the raw `HttpErrorResponse`.
2. Why not retry POST? The server may have saved the quote even though the reply was lost.
3. Why a characterization test if unit tests exist? Unit tests fake the server, so they repeat our assumptions. This one asks the real server.
