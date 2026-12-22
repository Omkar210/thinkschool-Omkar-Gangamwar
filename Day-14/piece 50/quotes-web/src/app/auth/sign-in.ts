import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormField, FormRoot, form, required } from '@angular/forms/signals';
import { firstValueFrom } from 'rxjs';
import { AuthService } from './auth.service';

@Component({
  selector: 'app-sign-in',
  imports: [FormField, FormRoot],
  templateUrl: './sign-in.html',
  styleUrl: '../quotes/quote-form.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SignIn {
  private readonly auth = inject(AuthService);

  private readonly model = signal({ email: '', password: '' });
  readonly formError = signal('');

  readonly signInForm = form(
    this.model,
    (path) => {
      required(path.email, { message: 'Email is required.' });
      required(path.password, { message: 'Password is required.' });
    },
    {
      submission: {
        action: async () => {
          this.formError.set('');
          const { email, password } = this.model();
          try {
            await firstValueFrom(this.auth.login(email, password));
          } catch (error) {
            this.formError.set(this.describe((error as HttpErrorResponse).status));
          }
          return undefined;
        },
        onInvalid: () => {
          if (this.signInForm.email().invalid()) {
            this.signInForm.email().focusBoundControl();
          } else {
            this.signInForm.password().focusBoundControl();
          }
        },
      },
    },
  );

  private describe(status: number): string {
    switch (status) {
      case 0:
        return 'Cannot reach the API. Is QuotesApi running?';
      case 401:
        return 'Invalid email or password.';
      default:
        return `Sign in failed (${status}).`;
    }
  }
}
