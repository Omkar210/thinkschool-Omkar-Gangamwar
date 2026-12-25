import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { AuthService } from './auth.service';

// Adds "Authorization: Bearer <token>" to API calls, except the auth endpoints themselves.
// The same value also goes in X-Authorization: on Azure, Static Web Apps replaces
// Authorization before the request reaches the backend (see proxy/QuotesProxy).
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const token = inject(AuthService).token();
  if (token === null || !request.url.startsWith('/api/') || request.url.startsWith('/api/auth/')) {
    return next(request);
  }
  return next(request.clone({ setHeaders: { Authorization: `Bearer ${token}`, 'X-Authorization': `Bearer ${token}` } }));
};
