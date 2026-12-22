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
