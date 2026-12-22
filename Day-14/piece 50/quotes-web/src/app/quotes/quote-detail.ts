import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, effect, inject, input, output, signal } from '@angular/core';
import { describeHttpError } from './http-error-message';
import { Quote } from './quote.models';
import { QuoteService } from './quote.service';

type DetailStatus = 'loading' | 'loaded' | 'error';

@Component({
  selector: 'app-quote-detail',
  templateUrl: './quote-detail.html',
  styleUrl: './quote-detail.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteDetail {
  private readonly quoteService = inject(QuoteService);

  // Signal input: the parent passes the id of the selected quote.
  readonly id = input.required<number>();
  readonly closed = output<void>();

  readonly quote = signal<Quote | null>(null);
  readonly status = signal<DetailStatus>('loading');
  readonly errorMessage = signal('');

  constructor() {
    // Re-runs whenever id() changes. The cleanup cancels the previous request, so if the user
    // clicks quote 3 and then quote 7 quickly, a late answer for 3 can never replace 7.
    effect((onCleanup) => {
      const id = this.id();
      this.status.set('loading');
      this.quote.set(null);

      const subscription = this.quoteService.getById(id).subscribe({
        next: (quote) => {
          this.quote.set(quote);
          this.status.set('loaded');
        },
        error: (error: HttpErrorResponse) => {
          this.errorMessage.set(describeHttpError(error));
          this.status.set('error');
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }
}
