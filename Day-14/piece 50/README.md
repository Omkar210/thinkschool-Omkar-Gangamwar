# Day 14 / piece 50 - Signal Forms vs reactive forms, same create-a-quote form

Copy of piece 49 (untouched). Piece 49 had already built the form with Signal Forms, so no reactive-forms version existed to compare against. This piece adds that twin (`quote-form-reactive.*`), runs one test suite against both, and fixes what the suite found.
Angular 21.2.28. Run: `cd quotes-web; npm install; npm start` (QuotesApi on :5282). Test: `npm test -- --watch=false`. A two-button toggle switches implementation.

## 1. Brief to the agent

> Rebuild the create-a-quote form with the Signal Forms preview (`@angular/forms/signals`) and keep a reactive-forms version of the same form for comparison. Real Week-1 contract: `POST /api/quotes` with body `{ author, text }`, Bearer token (`quotes.write`), `author` 1-200 and `text` 1-1000 characters **after trimming**, 201 `{ id, author, text }`, 400 `{ errors: { author: [...], text: [...] } }`. No other fields. Same labels, `aria-invalid`, `aria-describedby`, focus to first invalid field, `inject()`, no `any`. Run ONE Vitest suite against both: pristine/dirty/touched, validators, error display, clean submit, failed submit. Say honestly where Signal Forms is simpler and where it is rough; do not claim parity without a test.

## 2. Agent output (Signal Forms version, verbatim)

**`quote-form.ts`**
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
        return fieldErrors;
      }
      // A 400 about something this form has no field for (a renamed or new field in the
      // API contract) must not be silent: show it above the form.
      this.formError.set(Object.values(problem.errors).flat().join(' ') || this.describe(400));
      return undefined;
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

**`quote-form.html`**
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

The reactive twin is `quote-form-reactive.ts` / `.html` in the same folder.

## 3. Verification log

`ng build` passed. `ng test`: 54 of 54 passed (20 form tests run against each implementation, plus 14 list and detail tests). No `any`.
Browser checks used a local mock with the same trim and length rules as `Quote.Create`. **Not run against the real API** (it was not running). **No screen reader** run.

| State / edge | Signal Forms | Reactive forms |
|---|---|---|
| Start: not dirty, not touched, no error | pass | pass |
| Type: dirty, not touched, no error yet | pass | pass |
| Blur an empty field: touched, still pristine, error shown | pass | pass |
| Empty submit: both errors, focus on Author, no request | pass | pass |
| Whitespace only; 200/1000 valid; 201/1001 invalid; 200 padded with spaces valid | pass | pass |
| Submitting: "Saving...", second submit sends nothing | pass | pass |
| Clean submit: status message, fields cleared, pristine and untouched again | pass | pass |
| Failed submit: 400 on a field (message, `aria-invalid`, focus), 401, 500 | pass | pass |
| 400 naming no known field | **failed, fixed** | **failed, fixed** |
| Two server messages on one field | pass | **failed, fixed** |
| axe | 0 violations | 0 violations |

In the browser: keyboard sign-in, then the reactive form's empty and clean submits by keyboard; its 400 and 500 and the Signal form's dirty/touched and 400 were driven by script.

**What the agent got wrong**
1. **Silent 400 (both forms, and still in piece 49).** A 400 keyed on a field the form does not have, for example `{ errors: { source: [...] } }` after the API gains a required field, showed nothing at all. Now the messages appear above the form.
2. **Reactive twin dropped messages.** It showed only `errors.text[0]`. It now joins all of them.

A false alarm, checked and dismissed: Author read `ng-untouched` right after Tab in the reactive form. The check had run before the render; a later read showed touched and the error.

## Signal Forms vs reactive forms (for this form)

**Simpler with Signal Forms**
- The model is a plain signal and the field types come from it. No `FormGroup` / `FormControl` wiring.
- The character counter is a `computed()`. Reactive needs `toSignal(valueChanges)` to work zoneless.
- `submit()` marks all fields touched and ignores a second submit while one runs. Reactive needs both by hand (`markAllAsTouched()`, a `submitting` signal).
- Server errors are returned from the submit action with a target field.
- `focusBoundControl()` replaces two `viewChild` element refs.

**Still rough**
- Marked experimental in 21.2: the API can change.
- Not shorter here: 151 + 52 lines against 142 + 40 for reactive.
- No `pristine` flag, only `dirty`.
- No `ng-dirty` / `ng-touched` CSS classes by default, so class-based styles from a reactive app stop matching.
- A test has to wait one extra macrotask after `whenStable()` before the submit result is visible.
- The built-in `required` / `maxLength` count untrimmed text, the same as reactive `Validators`. Both needed a custom validator.

## What breaks if the Week-1 contract changes
- `author` or `text` renamed: the body carries the old name, the API answers 400 with the new key, and the message now shows above the form instead of on the field. The list would also render blank.
- New required field: every create is 400. The message is visible, but there is no input to fix it.
- Tightened length (author 100): both forms still allow 200 (`quote-limits.ts` is a copy). The API's 400 shows on the field; the hint is wrong.
- 400 shape changes from `{ errors: {...} }` to something else: a generic "(400)" alert.
- Login response renames `access_token`: every create returns 401.

## Mentor review questions
1. What does zoneless change for reactive forms? A `FormControl` is not a signal, so async updates need a signal to change (here `submitting`) for the view to redraw.
2. Why custom validators in both? The API trims before it counts.
3. Would you ship Signal Forms today? Only where an experimental API is acceptable.
