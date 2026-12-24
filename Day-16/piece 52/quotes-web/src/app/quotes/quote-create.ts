import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { QuoteForm } from './quote-form';
import { QuoteFormReactive } from './quote-form-reactive';

// The /quotes/new screen: the same form built twice (Day 14), one rendered at a time.
@Component({
  selector: 'app-quote-create',
  imports: [QuoteForm, QuoteFormReactive],
  template: `
    <div role="group" aria-label="Form implementation">
      <button type="button" [attr.aria-pressed]="!reactive()" (click)="reactive.set(false)">Signal Forms</button>
      <button type="button" [attr.aria-pressed]="reactive()" (click)="reactive.set(true)">Reactive forms</button>
    </div>
    @if (reactive()) {
      <app-quote-form-reactive />
    } @else {
      <app-quote-form />
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteCreate {
  protected readonly reactive = signal(false);
}
