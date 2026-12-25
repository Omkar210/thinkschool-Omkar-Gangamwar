import { ChangeDetectionStrategy, Component, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiError } from '../core/api-error';
import { Quote } from './quote.models';
import { parseQuoteId } from './quote-id';
import { QuoteService } from './quote.service';
import { QuotesStore } from './quotes.store';

type DetailStatus = 'loading' | 'loaded' | 'error';

@Component({
  selector: 'app-quote-detail',
  imports: [RouterLink],
  templateUrl: './quote-detail.html',
  styleUrl: './quote-detail.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteDetail {
  private readonly quoteService = inject(QuoteService);
  private readonly store = inject(QuotesStore);

  // Filled by the router from quotes/:id. A route parameter is always a string.
  readonly id = input.required<string>();

  readonly quote = signal<Quote | null>(null);
  readonly status = signal<DetailStatus>('loading');
  readonly errorMessage = signal('');

  constructor() {
    // Re-runs whenever id() changes. The cleanup cancels the previous request, so if the user
    // clicks quote 3 and then quote 7 quickly, a late answer for 3 can never replace 7.
    effect((onCleanup) => {
      const id = parseQuoteId(this.id());
      if (id === null) {
        this.quote.set(null);
        this.errorMessage.set('That is not a valid quote id.');
        this.status.set('error');
        return;
      }
      // Show what the list already had, then replace it with the API's current answer.
      const preview = this.store.cachedQuote(id);
      this.quote.set(preview);
      this.status.set(preview ? 'loaded' : 'loading');

      const subscription = this.quoteService.getById(id).subscribe({
        next: (quote) => {
          this.quote.set(quote);
          this.status.set('loaded');
        },
        error: (error: ApiError) => {
          this.quote.set(null); // a deleted quote must not stay on screen
          this.errorMessage.set(error.message);
          this.status.set('error');
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }
}
