import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from './app.routes';
import { AuthService } from './auth/auth.service';
import { safeReturnUrl } from './auth/sign-in';
import { errorInterceptor } from './core/error.interceptor';

describe('routes', () => {
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([errorInterceptor])),
        provideHttpClientTesting(),
        provideRouter(routes, withComponentInputBinding()),
      ],
    });
    harness = await RouterTestingHarness.create();
  });

  const url = () => TestBed.inject(Router).url;
  const text = () => harness.routeNativeElement!.textContent;

  it('sends a signed-out visitor from /quotes/new to sign-in', async () => {
    await harness.navigateByUrl('/quotes/new');
    expect(url()).toBe('/sign-in?returnUrl=%2Fquotes%2Fnew');
    expect(text()).toContain('Sign in');
  });

  it('lets a signed-in user open /quotes/new', async () => {
    const http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).login('a@b.c', 'pw').subscribe();
    http.expectOne('/api/auth/login').flush({ access_token: 't', refresh_token: 'r', expires_in: 60 });

    await harness.navigateByUrl('/quotes/new');
    expect(url()).toBe('/quotes/new');
    expect(text()).toContain('Add a quote');
  });

  it('passes :id to the detail screen', async () => {
    await harness.navigateByUrl('/quotes/7');
    TestBed.inject(HttpTestingController).expectOne('/api/quotes/7');
  });

  it('shows not-found for an unknown path', async () => {
    await harness.navigateByUrl('/nope');
    expect(text()).toContain('Page not found');
  });

  it('accepts only an in-app returnUrl', () => {
    expect(safeReturnUrl('/quotes/new')).toBe('/quotes/new');
    expect(safeReturnUrl('https://evil.example')).toBe('/quotes');
    expect(safeReturnUrl('//evil.example')).toBe('/quotes');
    expect(safeReturnUrl(undefined)).toBe('/quotes');
  });
});
