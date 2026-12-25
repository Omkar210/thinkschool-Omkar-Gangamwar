import { HttpInterceptorFn } from '@angular/common/http';
import { authInterceptor } from '../auth/auth.interceptor';
import { errorInterceptor } from './error.interceptor';
import { retryInterceptor } from './retry.interceptor';

// Order matters. Requests go left to right, responses come back right to left:
// errorInterceptor is first so it maps only the FINAL failure; retryInterceptor sits inside it
// so it still sees the raw HttpErrorResponse.
export const appInterceptors: HttpInterceptorFn[] = [errorInterceptor, retryInterceptor, authInterceptor];
