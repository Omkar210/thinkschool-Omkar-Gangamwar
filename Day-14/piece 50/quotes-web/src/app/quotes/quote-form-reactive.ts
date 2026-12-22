import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, afterNextRender, inject, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidatorFn } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { AUTHOR_MAX_LENGTH, TEXT_MAX_LENGTH } from './quote-limits';
import { QuoteService } from './quote.service';

// Same rule as Quote.Create: trim first, then 1..max. Validators.required and
// Validators.maxLength look at the raw text, exactly like their Signal Forms cousins.
function trimmedLength(max: number): ValidatorFn {
  return (control: AbstractControl<string>) => {
    const length = control.value.trim().length;
    if (length === 0) {
      return { required: true };
    }
    return length > max ? { maxLength: true } : null;
  };
}

interface ValidationProblem {
  errors?: Record<string, string[]>;
}

@Component({
  selector: 'app-quote-form-reactive',
  imports: [ReactiveFormsModule],
  templateUrl: './quote-form-reactive.html',
  styleUrl: './quote-form.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteFormReactive {
  private readonly quoteService = inject(QuoteService);
  private readonly authorInput = viewChild.required<ElementRef<HTMLInputElement>>('authorInput');
  private readonly textInput = viewChild.required<ElementRef<HTMLTextAreaElement>>('textInput');

  readonly authorMax = AUTHOR_MAX_LENGTH;
  readonly textMax = TEXT_MAX_LENGTH;

  readonly quoteForm = new FormGroup({
    author: new FormControl('', { nonNullable: true, validators: trimmedLength(AUTHOR_MAX_LENGTH) }),
    text: new FormControl('', { nonNullable: true, validators: trimmedLength(TEXT_MAX_LENGTH) }),
  });

  // Zoneless: a FormControl is not a signal. Anything the template must react to after an
  // async step has to be a signal (or come with one that changes at the same time).
  readonly submitting = signal(false);
  readonly formError = signal('');
  readonly savedMessage = signal('');
  private readonly textValue = toSignal(this.quoteForm.controls.text.valueChanges, { initialValue: '' });

  constructor() {
    afterNextRender(() => this.authorInput().nativeElement.focus());
  }

  textLength(): number {
    return this.textValue().length;
  }

  errorMessage(field: 'author' | 'text'): string {
    const control = this.quoteForm.controls[field];
    if (!control.touched || control.errors === null) {
      return '';
    }
    const label = field === 'author' ? 'Author' : 'Quote text';
    const max = field === 'author' ? AUTHOR_MAX_LENGTH : TEXT_MAX_LENGTH;
    if (control.errors['server']) {
      return String(control.errors['server']);
    }
    return control.errors['required'] ? `${label} is required.` : `${label} must not exceed ${max} characters.`;
  }

  showInvalid(field: 'author' | 'text'): boolean {
    const control = this.quoteForm.controls[field];
    return control.invalid && control.touched;
  }

  async submit(): Promise<void> {
    if (this.submitting()) {
      return; // reactive forms have no built-in double-submit guard
    }
    this.quoteForm.markAllAsTouched();
    if (this.quoteForm.invalid) {
      this.focusFirstInvalidField();
      return;
    }
    this.submitting.set(true);
    this.formError.set('');
    this.savedMessage.set('');
    const { author, text } = this.quoteForm.getRawValue();
    try {
      await firstValueFrom(this.quoteService.create(author.trim(), text.trim()));
      this.quoteForm.reset();
      this.savedMessage.set('Quote saved.');
    } catch (error) {
      this.handleServerError(error as HttpErrorResponse);
    } finally {
      this.submitting.set(false);
    }
  }

  private handleServerError(error: HttpErrorResponse): void {
    const problem = error.error as ValidationProblem | null;
    if (error.status === 400 && problem?.errors) {
      for (const field of ['author', 'text'] as const) {
        const messages = problem.errors[field];
        if (messages?.length) {
          this.quoteForm.controls[field].setErrors({ server: messages.join(' ') });
        }
      }
      if (this.quoteForm.invalid) {
        this.focusFirstInvalidField();
      } else {
        // Same fallback as the Signal Forms version: never swallow a 400.
        this.formError.set(Object.values(problem.errors).flat().join(' ') || this.describe(400));
      }
      return;
    }
    this.formError.set(this.describe(error.status));
  }

  private describe(status: number): string {
    switch (status) {
      case 0:
        return 'Cannot reach the API. Is QuotesApi running?';
      case 401:
        return 'Your session expired. Reload the page and sign in again.';
      case 403:
        return 'Your account is not allowed to create quotes (403).';
      default:
        return `The API returned an error (${status}). Nothing was saved.`;
    }
  }

  private focusFirstInvalidField(): void {
    if (this.quoteForm.controls.author.invalid) {
      this.authorInput().nativeElement.focus();
    } else if (this.quoteForm.controls.text.invalid) {
      this.textInput().nativeElement.focus();
    }
  }
}
