import { Component, inject } from '@angular/core';
import { AuthService } from './auth/auth.service';
import { SignIn } from './auth/sign-in';
import { QuoteForm } from './quotes/quote-form';
import { QuoteList } from './quotes/quote-list';

@Component({
  selector: 'app-root',
  imports: [QuoteList, QuoteForm, SignIn],
  template: `
    <main>
      @if (auth.isSignedIn()) {
        <app-quote-form />
      } @else {
        <app-sign-in />
      }
      <app-quote-list />
    </main>
  `,
})
export class App {
  protected readonly auth = inject(AuthService);
}
