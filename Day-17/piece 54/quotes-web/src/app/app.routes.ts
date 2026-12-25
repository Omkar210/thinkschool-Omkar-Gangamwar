import { Routes } from '@angular/router';
import { authGuard } from './auth/auth.guard';

// Every screen is lazy: loadComponent makes the build put it in its own JavaScript file,
// which the browser downloads the first time that route is opened.
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'quotes' },
  {
    path: 'quotes',
    title: 'Quotes',
    loadComponent: () => import('./quotes/quote-list').then((m) => m.QuoteList),
  },
  // Must stay above quotes/:id, otherwise "new" would be read as an id.
  {
    path: 'quotes/new',
    title: 'Add a quote',
    // Creating needs a token (POST /api/quotes). Reading is anonymous, so the other routes are open.
    canActivate: [authGuard],
    loadComponent: () => import('./quotes/quote-create').then((m) => m.QuoteCreate),
  },
  {
    // :id is the "id" field of { id, author, text }.
    path: 'quotes/:id',
    title: 'Quote',
    loadComponent: () => import('./quotes/quote-detail').then((m) => m.QuoteDetail),
  },
  {
    path: 'sign-in',
    title: 'Sign in',
    loadComponent: () => import('./auth/sign-in').then((m) => m.SignIn),
  },
  {
    path: '**',
    title: 'Page not found',
    loadComponent: () => import('./not-found').then((m) => m.NotFound),
  },
];
