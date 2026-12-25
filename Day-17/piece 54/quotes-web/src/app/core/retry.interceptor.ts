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
