import { Component, inject, signal } from '@angular/core';
import { AuthService } from './auth/auth.service';
import { SignIn } from './auth/sign-in';
import { QuoteForm } from './quotes/quote-form';
import { QuoteFormReactive } from './quotes/quote-form-reactive';
import { QuoteList } from './quotes/quote-list';

@Component({
  selector: 'app-root',
  imports: [QuoteList, QuoteForm, QuoteFormReactive, SignIn],
  template: `
    <main>
      @if (auth.isSignedIn()) {
        <!-- Same form built twice, for the comparison. Only one is rendered, so ids stay unique. -->
        <div role="group" aria-label="Form implementation">
          <button type="button" [attr.aria-pressed]="!reactive()" (click)="reactive.set(false)">Signal Forms</button>
          <button type="button" [attr.aria-pressed]="reactive()" (click)="reactive.set(true)">Reactive forms</button>
        </div>
        @if (reactive()) {
          <app-quote-form-reactive />
        } @else {
          <app-quote-form />
        }
      } @else {
        <app-sign-in />
      }
      <app-quote-list />
    </main>
  `,
})
export class App {
  protected readonly auth = inject(AuthService);
  protected readonly reactive = signal(false);
}
