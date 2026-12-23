import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormField, FormRoot, form, required } from '@angular/forms/signals';
import { firstValueFrom } from 'rxjs';
import { ApiError } from '../core/api-error';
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
            const apiError = error as ApiError;
            // Here a 401 means wrong credentials, not an expired session.
            this.formError.set(apiError.status === 401 ? 'Invalid email or password.' : apiError.message);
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
}
