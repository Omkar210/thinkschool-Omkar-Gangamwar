# Day 16 / piece 52 - Routing, lazy loading, guards

Copy of Day-15/piece 51 (untouched), with routes, an auth guard, a detail route and a View Transition, against the real Week-1 API (`Day-12/piece 46`).
Run: `cd quotes-web; npm install; npm start` (API on :5282, or set `QUOTES_API_URL`). Tests: `npm test -- --watch=false`.

## 1. Brief to the agent

> Add routing to the quotes app against the real Week-1 API. `GET /api/quotes?page=N&size=N` returns `{ page, size, totalCount, items: [{ id, author, text }] }`; `GET /api/quotes/{id}` (int) returns `{ id, author, text }`, or 404 with an empty body; `POST /api/quotes` needs a bearer token. Routes: list `/quotes` (page and size in the query string), detail `/quotes/:id` where `:id` is that `id` field, create `/quotes/new` behind a functional auth guard, sign-in with a return URL, not-found. Every screen lazy loaded. View Transition between list and detail, off for reduced motion. A missing or invalid id must show a message, and an invalid one must not call the API. Verify in a real browser: guard redirect and pass, lazy chunks in the network log, bad ids.

The guard is on `/quotes/new` because that is the only screen the API protects. Both reads are anonymous.

## 2. Agent output

**`src/app/app.routes.ts`**
```ts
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
```

**`src/app/auth/auth.guard.ts`**
```ts
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

// Lets signed-in users through. Everyone else goes to /sign-in, which sends them back
// afterwards. This is for convenience only: the API still checks the token on every write.
export const authGuard: CanActivateFn = (_route, state) => {
  if (inject(AuthService).isSignedIn()) {
    return true;
  }
  return inject(Router).createUrlTree(['/sign-in'], { queryParams: { returnUrl: state.url } });
};
```

**`src/app/app.config.ts`**
```ts
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { ViewTransitionInfo, provideRouter, withComponentInputBinding, withViewTransitions } from '@angular/router';
import { routes } from './app.routes';
import { appInterceptors } from './core/interceptors';

// Changing only ?page= stays on the same screen, so it should not animate.
function skipWhenOnlyQueryChanges({ transition, from, to }: ViewTransitionInfo): void {
  if (pathOf(from) === pathOf(to)) {
    transition.skipTransition();
  }
}

function pathOf(snapshot: ViewTransitionInfo['from']): string {
  const segments: string[] = [];
  for (let route = snapshot.firstChild; route !== null; route = route.firstChild) {
    segments.push(...route.url.map((segment) => segment.path));
  }
  return segments.join('/');
}

// No zone.js and no provideZoneChangeDetection: Angular 21 is zoneless by default.
// Change detection runs when a signal read by a template changes, not after every async event.
export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(withInterceptors(appInterceptors)),
    provideRouter(
      routes,
      // Route and query parameters arrive in the component as inputs.
      withComponentInputBinding(),
      // Wraps each navigation in the browser's View Transitions API, where it exists.
      // The first load has no previous screen to animate from.
      withViewTransitions({ skipInitialTransition: true, onViewTransitionCreated: skipWhenOnlyQueryChanges }),
    ),
  ],
};
```

**`src/app/quotes/quote-detail.ts`**
```ts
import { ChangeDetectionStrategy, Component, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiError } from '../core/api-error';
import { Quote } from './quote.models';
import { parseQuoteId } from './quote-id';
import { QuoteService } from './quote.service';

type DetailStatus = 'loading' | 'loaded' | 'error';

@Component({
  selector: 'app-quote-detail',
  imports: [RouterLink],
  templateUrl: './quote-detail.html',
  styleUrl: './quote-detail.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteDetail {
  private readonly quoteService = inject(QuoteService);

  // Filled by the router from quotes/:id. A route parameter is always a string.
  readonly id = input.required<string>();

  readonly quote = signal<Quote | null>(null);
  readonly status = signal<DetailStatus>('loading');
  readonly errorMessage = signal('');

  constructor() {
    // Re-runs whenever id() changes. The cleanup cancels the previous request, so if the user
    // clicks quote 3 and then quote 7 quickly, a late answer for 3 can never replace 7.
    effect((onCleanup) => {
      const id = parseQuoteId(this.id());
      if (id === null) {
        this.quote.set(null);
        this.errorMessage.set('That is not a valid quote id.');
        this.status.set('error');
        return;
      }
      // Show what the list already had, then replace it with the API's current answer.
      const preview = this.quoteService.cachedQuote(id);
      this.quote.set(preview);
      this.status.set(preview ? 'loaded' : 'loading');

      const subscription = this.quoteService.getById(id).subscribe({
        next: (quote) => {
          this.quote.set(quote);
          this.status.set('loaded');
        },
        error: (error: ApiError) => {
          this.quote.set(null); // a deleted quote must not stay on screen
          this.errorMessage.set(error.message);
          this.status.set('error');
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }
}
```

**`src/app/quotes/quote-detail.html`**
```html
<article class="detail">
  <a routerLink="/quotes" queryParamsHandling="preserve">Back to quotes</a>

  @switch (status()) {
    @case ('loading') {
      <p role="status">Loading quote...</p>
    }
    @case ('error') {
      <p role="alert" class="error">{{ errorMessage() }}</p>
    }
    @case ('loaded') {
      @if (quote(); as q) {
        <h1>Quote #{{ q.id }}</h1>
        <!-- Same name as the row in the list: the browser morphs one into the other. -->
        <blockquote [style.view-transition-name]="'quote-' + q.id">{{ q.text }}</blockquote>
        <p>by <cite>{{ q.author }}</cite></p>
      }
    }
  }
</article>
```

**`src/app/quotes/quote-id.ts`**
```ts
// The API route is /api/quotes/{id:int}: a positive 32-bit integer. Anything else in the
// address bar ("abc", "0", "1.5", "99999999999") cannot exist, so it is not sent.
const MAX_INT32 = 2_147_483_647;

export function parseQuoteId(value: string): number | null {
  if (!/^[1-9][0-9]*$/.test(value)) {
    return null;
  }
  const id = Number(value);
  return id <= MAX_INT32 ? id : null;
}
```

## 3. Verification log

Real API from `Day-12/piece 46` on :5299 with a throwaway SQL Server container and 12 seeded quotes. Dev server on :4400.

| Exercised | Result |
|---|---|
| Unit tests | 77 of 77 passed |
| Contract test (live API) | 7 of 7 passed |
| `ng build` | Passed. Separate lazy chunks: quote-list, quote-detail, quote-create, sign-in, not-found |
| Open a row | New request `chunk-WFWYKSRF.js` (contains `QuoteDetail`), then `GET /api/quotes/2` |
| Guard, signed out: "Add quote" | Redirect to `/sign-in?returnUrl=%2Fquotes%2Fnew`; `QuoteCreate` chunk not downloaded |
| Guard, signed in | Lands on `/quotes/new`, its chunk downloads then, focus on Author |
| Reload `/quotes/new` | Redirect again (token is in memory only) |
| `?returnUrl=https://example.com` | Stays in the app: lands on `/quotes` |
| `/quotes/abc` | "That is not a valid quote id.", no API request |
| `/quotes/999999` | `GET` 404, "That quote does not exist (404)..." |
| `/nope` | "Page not found" |
| Next page | `?page=2&size=5`, transition skipped |
| Browser Back from a detail on page 2 | Back on page 2 |
| View transition, list to detail and back | `::view-transition-group(quote-2)` animated in both directions |

`0`, `-3`, `1.5`, `1e3` and `2147483648` as ids are covered by unit tests only.

**Bug caught and fixed: the View Transition had nothing to move to.** The first version had a matching `view-transition-name` on the row and on the detail quote, and looked correct in the code. In the browser, at the moment the new screen was captured it had no named element and showed only "Loading quote...", because `GET /api/quotes/{id}` had not answered yet. So the page only cross-faded. Fix: `QuoteService` keeps the last list page; the detail shows that `{ id, author, text }` at once and then replaces it with the API's answer. A 404 removes the preview. The list does the same on the way back.

**Also fixed:** the first page load waited for a transition that had no previous screen (blank in the preview pane until it painted). Now `skipInitialTransition: true`.

**Known and left:** in development mode Angular writes "AbortError: Transition was skipped" to the console when the page number changes.

**Not checked:** no screen reader; focus does not move to the new heading after navigation; the animation was confirmed through the browser's animation list, not judged by eye; reduced motion not tried.

## What breaks if the API changes

- `id` renamed: the row links break. The contract test checks the key names and fails first.
- `id` becomes a GUID: `parseQuoteId` rejects every id, so every detail shows "not a valid quote id". Change that one file.
- `GET /api/quotes/{id}` moves or is removed: every detail shows the preview and then "does not exist (404)", which is misleading.
- Reads start requiring a token: add `canActivate: [authGuard]` to the two read routes.
- The guard only checks that a token exists, not that it is still valid. An expired token passes the guard and the POST answers 401.

## Folder by folder

| Folder / file | What is in it |
|---|---|
| `quotes-web/contract/` | Live test of the real API. |
| `quotes-web/src/app/app.routes.ts` | The map: which URL loads which screen, and which one is guarded. |
| `quotes-web/src/app/app.ts`, `app.config.ts`, `not-found.ts` | Frame with the menu and `router-outlet`, router setup, 404 screen. |
| `quotes-web/src/app/auth/` | Guard, sign-in screen, token service, header interceptor. |
| `quotes-web/src/app/core/` | Interceptors and the typed error (Day 15). |
| `quotes-web/src/app/quotes/` | List, detail, create screen and its two forms, API service, id check, tests. |
| `quotes-web/src/` | `main.ts`, `index.html`, global styles with the transition rules. |
| `quotes-web/public/` | Favicon. |
| Top-level files | `proxy.conf.mjs` forwards `/api`; the rest are build and test settings. |

## Mentor review questions
1. What makes a route lazy? `loadComponent` with a dynamic `import()`, and no static import of that component elsewhere.
2. Is the guard security? No. It is navigation. The API checks the token on every write.
3. Why is `quotes/new` above `quotes/:id`? The first match wins, so `new` would otherwise be an id.
