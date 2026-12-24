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
