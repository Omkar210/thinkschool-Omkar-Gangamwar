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
