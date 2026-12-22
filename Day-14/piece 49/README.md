# Day 14 / piece 49 - accessible create-a-quote form (Signal Forms)

Builds on piece 48 (copied; piece 48 untouched). App: `quotes-web/`. Angular 21.2.28, `@angular/forms/signals` (Signal Forms, marked experimental in 21), axe-core as a dev dependency.
Run: `cd quotes-web; npm install; npm start` (needs QuotesApi on :5282). Test: `npm test -- --watch=false`.

## 1. Brief to the agent

> In `quotes-web` add a create-a-quote form with Angular Signal Forms (`@angular/forms/signals`). Real Week-1 contract (QuotesApi, `Models/Quote.cs`):
> - `POST /api/quotes` body `{ author, text }`. Needs `Authorization: Bearer <access_token>` (policy `quotes.write`): 401 without a token, 403 without the scope.
> - Rules, checked **after trimming**: `author` 1-200 characters, `text` 1-1000 characters.
> - 201 returns `{ id, author, text }`. 400 returns a ValidationProblem `{ errors: { author: [...], text: [...] } }` (field names are lower case).
> - Token comes from `POST /api/auth/login` `{ email, password }` which returns `{ access_token, refresh_token, expires_in }` (snake_case).
> Form rules: the fields are exactly `author` and `text`, no invented fields. Validators must match the API limits. A11y: every control has an associated `<label for>`; `aria-invalid` and `aria-describedby` on fields with an error (describedby points at ids that exist); fully keyboard operable (no click-only actions); on a failed submit focus moves to the first invalid field; a server 400 puts the API's message on the matching field and moves focus there. States to handle: empty, invalid, submitting (no double submit), success (announce it), server error (400, 401, 403, 500, network). `inject()` only, typed, no `any`. Add Vitest specs, including an axe run.

## 2. Agent output (verbatim, final state)

**`quotes/quote-form.ts`**
```ts
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, afterNextRender, computed, inject, signal } from '@angular/core';
import { FormField, FormRoot, SchemaPath, ValidationError, form, validate } from '@angular/forms/signals';
import { firstValueFrom } from 'rxjs';
import { AUTHOR_MAX_LENGTH, TEXT_MAX_LENGTH } from './quote-limits';
import { QuoteService } from './quote.service';

interface QuoteFormModel {
  author: string;
  text: string;
}

// Same rule as Quote.Create in the API: trim first, then 1..max characters. The built-in
// required() and maxLength() validators look at the raw text, so "   " would pass them and
// "  aaaa...  " (200 letters plus spaces) would wrongly fail.
function validateTrimmed(path: SchemaPath<string>, max: number, requiredMessage: string, maxMessage: string): void {
  validate(path, ({ value }) => {
    const trimmedLength = value().trim().length;
    if (trimmedLength === 0) {
      return { kind: 'required', message: requiredMessage };
    }
    if (trimmedLength > max) {
      return { kind: 'maxLength', message: maxMessage };
    }
    return undefined;
  });
}

// Shape of the API's 400 ValidationProblem: { errors: { author: ["..."], text: ["..."] } }.
interface ValidationProblem {
  errors?: Record<string, string[]>;
}

@Component({
  selector: 'app-quote-form',
  imports: [FormField, FormRoot],
  templateUrl: './quote-form.html',
  styleUrl: './quote-form.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteForm {
  private readonly quoteService = inject(QuoteService);

  readonly authorMax = AUTHOR_MAX_LENGTH;
  readonly textMax = TEXT_MAX_LENGTH;

  private readonly model = signal<QuoteFormModel>({ author: '', text: '' });

  // Problem not tied to one field: no token (401), no scope (403), API down (0), 5xx.
  readonly formError = signal('');
  readonly savedMessage = signal('');

  readonly quoteForm = form(
    this.model,
    (path) => {
      validateTrimmed(
        path.author,
        AUTHOR_MAX_LENGTH,
        'Author is required.',
        `Author must not exceed ${AUTHOR_MAX_LENGTH} characters.`,
      );
      validateTrimmed(
        path.text,
        TEXT_MAX_LENGTH,
        'Quote text is required.',
        `Quote text must not exceed ${TEXT_MAX_LENGTH} characters.`,
      );
    },
    {
      submission: {
        action: async () => this.save(),
        // Validation failed: send the keyboard / screen-reader user to the first broken field.
        onInvalid: () => this.focusFirstInvalidField(),
      },
    },
  );

  constructor() {
    // This form replaces the sign-in form, which had the focus. When the focused element is
    // removed, the browser drops focus to <body> and the next Tab lands somewhere unrelated
    // (it landed on a list row). Put focus on the first field instead.
    afterNextRender(() => this.quoteForm.author().focusBoundControl());
  }

  readonly textLength = computed(() => this.model().text.length);

  private async save(): Promise<ValidationError.WithFieldTree[] | undefined> {
    this.formError.set('');
    this.savedMessage.set('');
    // Send the trimmed values: that is what the API stores.
    const author = this.model().author.trim();
    const text = this.model().text.trim();
    try {
      await firstValueFrom(this.quoteService.create(author, text));
    } catch (error) {
      return this.handleServerError(error as HttpErrorResponse);
    }
    this.model.set({ author: '', text: '' });
    this.quoteForm().reset();
    this.savedMessage.set('Quote saved.');
    return undefined;
  }

  // 400 -> put the API's messages on the matching fields. Anything else -> one form-level alert.
  private handleServerError(error: HttpErrorResponse): ValidationError.WithFieldTree[] | undefined {
    const problem = error.error as ValidationProblem | null;
    if (error.status === 400 && problem?.errors) {
      const fieldErrors: ValidationError.WithFieldTree[] = [];
      for (const message of problem.errors['author'] ?? []) {
        fieldErrors.push({ kind: 'server', message, fieldTree: this.quoteForm.author });
      }
      for (const message of problem.errors['text'] ?? []) {
        fieldErrors.push({ kind: 'server', message, fieldTree: this.quoteForm.text });
      }
      // Like a client-side error: send keyboard and screen-reader users to the first bad field.
      // (submit() has already marked every field touched, so the messages are visible.)
      if (fieldErrors.length > 0) {
        fieldErrors[0].fieldTree().focusBoundControl();
      }
      return fieldErrors;
    }
    this.formError.set(this.describe(error.status));
    return undefined;
  }

  private describe(status: number): string {
    switch (status) {
      case 0:
        return 'Cannot reach the API. Is QuotesApi running?';
      case 401:
        // The token lives in memory and there is no refresh flow, so reloading is the only way back.
        return 'Your session expired. Reload the page and sign in again.';
      case 403:
        return 'Your account is not allowed to create quotes (403).';
      default:
        return `The API returned an error (${status}). Nothing was saved.`;
    }
  }

  private focusFirstInvalidField(): void {
    if (this.quoteForm.author().invalid()) {
      this.quoteForm.author().focusBoundControl();
    } else if (this.quoteForm.text().invalid()) {
      this.quoteForm.text().focusBoundControl();
    }
  }
}
```

**`quotes/quote-form.html`**
```html
<form [formRoot]="quoteForm" class="quote-form" aria-labelledby="form-title">
  <h2 id="form-title">Add a quote</h2>

  @if (formError()) {
    <p class="form-error" role="alert">{{ formError() }}</p>
  }

  <div class="field">
    <label for="author">Author</label>
    <input
      id="author"
      type="text"
      autocomplete="off"
      [formField]="quoteForm.author"
      [attr.aria-invalid]="quoteForm.author().invalid() && quoteForm.author().touched()"
      aria-describedby="author-hint author-error"
    />
    <p id="author-hint" class="hint">Up to {{ authorMax }} characters.</p>
    <p id="author-error" class="error">
      @if (quoteForm.author().touched()) {
        @for (error of quoteForm.author().errors(); track error.kind) {
          {{ error.message }}
        }
      }
    </p>
  </div>

  <div class="field">
    <label for="text">Quote</label>
    <textarea
      id="text"
      rows="4"
      [formField]="quoteForm.text"
      [attr.aria-invalid]="quoteForm.text().invalid() && quoteForm.text().touched()"
      aria-describedby="text-hint text-error"
    ></textarea>
    <p id="text-hint" class="hint">{{ textLength() }} of {{ textMax }} characters.</p>
    <p id="text-error" class="error">
      @if (quoteForm.text().touched()) {
        @for (error of quoteForm.text().errors(); track error.kind) {
          {{ error.message }}
        }
      }
    </p>
  </div>

  <button type="submit" [attr.aria-disabled]="quoteForm().submitting()">
    {{ quoteForm().submitting() ? 'Saving...' : 'Add quote' }}
  </button>

  <p role="status" class="saved">{{ savedMessage() }}</p>
</form>
```

**`quotes/quote-limits.ts`**
```ts
// Mirrors QuotesApi/Models/Quote.cs: AuthorMaxLength = 200, TextMaxLength = 1000.
export const AUTHOR_MAX_LENGTH = 200;
export const TEXT_MAX_LENGTH = 1000;
```

**`quotes/quote.service.ts`**
```ts
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { Quote, QuotePage } from './quote.models';

@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);

  // Goes up by one after every successful create, so the list knows to reload.
  private readonly changeCount = signal(0);
  readonly changes = this.changeCount.asReadonly();

  // GET /api/quotes?page=1&size=10 (anonymous endpoint in Week-1 API).
  // HttpParams encodes the values, so nothing is glued into the URL by hand.
  getPage(page: number, size: number): Observable<QuotePage> {
    const params = new HttpParams().set('page', page).set('size', size);
    return this.http.get<QuotePage>('/api/quotes', { params });
  }

  // GET /api/quotes/{id}: 200 with { id, author, text }, or 404 when the id does not exist.
  getById(id: number): Observable<Quote> {
    return this.http.get<Quote>(`/api/quotes/${id}`);
  }

  // POST /api/quotes with { author, text }. Needs a Bearer token (quotes.write scope).
  // 201 with the new { id, author, text }, 400 ValidationProblem { errors: { author?, text? } },
  // 401 without a valid token, 403 without the scope.
  create(author: string, text: string): Observable<Quote> {
    return this.http
      .post<Quote>('/api/quotes', { author, text })
      .pipe(tap(() => this.changeCount.update((count) => count + 1)));
  }
}
```

**`auth/auth.service.ts`**
```ts
import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';

// Mirrors QuotesApi/Contracts/AuthContracts.cs LoginResponse (snake_case on the wire).
interface LoginResponse {
  access_token: string;
  refresh_token: string;
  expires_in: number;
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);

  // Kept in memory only: nothing is written to localStorage, so a page reload signs you out.
  private readonly accessToken = signal<string | null>(null);
  readonly token = this.accessToken.asReadonly();
  readonly isSignedIn = computed(() => this.accessToken() !== null);

  login(email: string, password: string): Observable<LoginResponse> {
    return this.http
      .post<LoginResponse>('/api/auth/login', { email, password })
      .pipe(tap((response) => this.accessToken.set(response.access_token)));
  }

  signOut(): void {
    this.accessToken.set(null);
  }
}
```

**`auth/auth.interceptor.ts`**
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

**`app.config.ts`**
```ts
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { authInterceptor } from './auth/auth.interceptor';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';

// No zone.js and no provideZoneChangeDetection: Angular 21 is zoneless by default.
// Change detection runs when a signal read by a template changes, not after every async event.
export const appConfig: ApplicationConfig = {
  providers: [provideBrowserGlobalErrorListeners(), provideHttpClient(withInterceptors([authInterceptor]))],
};
```

Also in the commit: `auth/sign-in.ts` + `sign-in.html` (the login form, same patterns), `quote-form.css`, `app.ts` (shows the sign-in form until signed in), and `quote-list.ts` (one added line: it reloads when `QuoteService.changes()` goes up).

## 3. Verification log

| Check | Result |
|---|---|
| `ng build` | passed |
| `ng test --watch=false` | 28 of 28 passed (the form tests passed on repeated runs). New: `quote-form.spec.ts`, 14 tests |
| `grep` for `: any`, `as any`, `<any>` | no matches |
| axe in the unit tests (jsdom) | 0 violations on the empty and the invalid form |
| axe in a real browser (the in-app browser, real layout, so colour contrast is checked) | 0 violations: sign-in form (30 rules passed), quote form in 500-error state (34), quote form with field errors showing (34) |
| Keyboard only, in the browser (Tab, Shift+Tab, Enter, typing; no mouse) | passed, details below |
| Real QuotesApi | **not run**: Docker was off. The browser checks ran against a local mock that applies the same trim and 200/1000 rules as `Quote.Create` and returns the same 400 shape. **Run it once against the real API before you submit** (step list at the end). |
| Real screen reader (NVDA, VoiceOver) | **not run**. Substitute evidence: axe, the browser accessibility tree (fields named "Email", "Password", "Sign in"), and a test that every `aria-describedby` id exists. |

States and edges exercised (keyboard, in the browser unless noted):
- **empty**: Enter on an empty form: both messages shown, `aria-invalid="true"` on both, focus on Author. Same on the sign-in form (focus on Email).
- **invalid**: five spaces in Author: "Author is required." (this is the case bug 1 below got wrong). Unit tests: 200 letters valid, 201 invalid, 1000 valid, 1001 invalid, 200 letters padded with spaces valid.
- **submitting**: button reads "Saving...", `aria-disabled="true"`, and focus stays on the button (a disabled button would drop focus). A second Enter sends nothing (unit test: only one request; Signal Forms also ignores a submit while one is running).
- **success**: "Quote saved." in a `role="status"` region, fields cleared, the list below reloaded from 1 to 2 quotes.
- **server 400**: the API message appears under the matching field, `aria-invalid="true"`, focus moves to that field, typed values kept.
- **server 401**: one `role="alert"` message, typed values kept. **500**: one alert "(500). Nothing was saved." with values kept. 403 and network failure: unit tests.
- Pressing Enter again after a 400 without editing does nothing except move focus back to the field: Signal Forms keeps a server error on a field until its value changes, so the form stays invalid. This is intended, and the message stays visible.

**Things the agent got wrong, caught and fixed:**
1. **Validators did not match the API.** First draft used the built-in `required()` and `maxLength()`. They look at the raw text, but `Quote.Create` trims first. So `"     "` passed the form and the API answered 400, and `"  " + 200 letters + "  "` was rejected by the form although the API accepts it. A test written from `Quote.Create` caught it. Replaced with one `validateTrimmed()` that trims, then checks 1..max. The form also sends the trimmed values.
2. **Focus lost after sign-in** (found with the keyboard in the browser). The sign-in form is removed when you sign in, so focus fell to `<body>` and the next Tab landed on a row in the list below, so typed text went nowhere. Fixed with `afterNextRender(() => author.focusBoundControl())`; test added.
3. **401 message pointed nowhere.** It said "Sign in again" but the sign-in form is hidden once signed in. Changed to "Your session expired. Reload the page and sign in again." (the token is in memory only, there is no refresh flow).
4. **My test, not the product:** the first server-400 test asserted before the form had applied the server result and failed. I wrongly suspected an untouched-field bug and added a `markAsTouched()`; reading the Signal Forms source showed `submit()` already touches every field, so I removed it and made the test wait for the result.

**Not explained:** once, the very first Enter on the empty quote form right after signing in showed no errors; repeating it gave the right result every time. I could not reproduce it.

**Not used: `@angular/aria`.** The form needs only native `<input>`, `<textarea>`, `<label>` and `<button>`, which already give the right roles and keyboard behaviour. `@angular/aria` provides headless widgets (listbox, combobox, menu, tabs and similar), and adding one here would replace working native controls with more code.

**What breaks if the Week-1 contract changes** (nothing checks the JSON at runtime):
- Limits change (for example author max 100): the form still allows 200, the API answers 400, and the 400 message is shown on the field, so it degrades well but the counter and hint are wrong. The limits are copied in `quote-limits.ts`, not read from the API.
- Error keys change (`author` becomes `Author` or `authorName`): the 400 body no longer matches, the field errors list is empty, `handleServerError` returns nothing, and the user sees no message at all.
- 400 body changes from `{ errors: {...} }` to a flat list: same silent failure.
- New required field (for example `source`): the form never sends it, every create is 400, and the message lands nowhere.
- `LoginResponse` renames `access_token`: the token is `undefined`, the form looks signed in, every create is 401.
- Scope policy changes so normal users get 403: shows "not allowed (403)", which is correct.
- Fix: validate the response and error shapes in `QuoteService`, and generate limits from the OpenAPI spec.

## Run it once on the real API (checklist)

1. Docker Desktop on, `docker start quotes-sql`, then `dotnet run --launch-profile http` in `Day-12/piece 46/QuotesApi`.
2. `npm start` here, open `http://localhost:4200`. Press Tab, type your dev user's email, Tab, password, Enter (you stay on the keyboard).
3. Press Enter on the empty form (errors, focus on Author). Type spaces in Author and Enter (still "Author is required."). Fill both and submit (Quote saved, list grows).
4. Add a quote with 201 letters in Author (error). Stop the API and submit (alert).

## Mentor review questions

1. Why not use the built-in `required()` and `maxLength()`? The API trims before it counts; the built-ins count raw text, so they disagree both ways.
2. Why `aria-disabled` and not `disabled` on the submit button? A disabled button loses focus, so a keyboard user would be thrown out of the form while it saves.
3. Why `aria-describedby` on the field and not only red text? Screen readers read the description when the field gets focus, and `aria-invalid` tells them there is an error.
4. Why does focus move on a failed submit? Otherwise a keyboard or screen-reader user does not know anything happened.
5. What would you add so a contract change fails loudly? Runtime validation of the API response and error shapes.
