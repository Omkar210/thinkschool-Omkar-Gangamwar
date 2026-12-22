import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { Quote } from './quote.models';
import { describeHttpError } from './http-error-message';
import { QuoteDetail } from './quote-detail';
import { QuoteService } from './quote.service';

type LoadStatus = 'loading' | 'loaded' | 'error';

@Component({
  selector: 'app-quote-list',
  imports: [QuoteDetail],
  templateUrl: './quote-list.html',
  styleUrl: './quote-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteList {
  private readonly quoteService = inject(QuoteService);

  readonly pageSizeOptions = [5, 10, 25];

  // The two writable signals the user controls.
  readonly page = signal(1);
  readonly pageSize = signal(5);

  // State that comes back from the API.
  // The quote whose detail is open. null = nothing selected.
  readonly selectedId = signal<number | null>(null);

  readonly quotes = signal<Quote[]>([]);
  readonly totalCount = signal(0);
  readonly status = signal<LoadStatus>('loading');
  readonly errorMessage = signal('');
  private readonly retryCount = signal(0);

  // Derived values. computed() re-runs only when a signal it read changes, and is cached.
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.totalCount() / this.pageSize())));
  readonly hasPrevious = computed(() => this.page() > 1);
  readonly hasNext = computed(() => this.page() < this.totalPages());
  // Derived from BOTH page and pageSize (and totalCount): "6-10 of 23".
  readonly rangeLabel = computed(() => {
    const total = this.totalCount();
    if (total === 0) {
      return 'No quotes';
    }
    const first = (this.page() - 1) * this.pageSize() + 1;
    const last = Math.min(this.page() * this.pageSize(), total);
    return `${first}-${last} of ${total}`;
  });

  constructor() {
    // effect() reads page() and pageSize(), so it re-runs whenever either changes.
    // onCleanup cancels the previous request, so a slow old response cannot overwrite a newer one.
    effect((onCleanup) => {
      const page = this.page();
      const size = this.pageSize();
      this.retryCount();
      this.quoteService.changes(); // a quote was created: load the page again

      this.status.set('loading');
      const subscription = this.quoteService.getPage(page, size).subscribe({
        next: (response) => {
          this.quotes.set(response.items);
          this.totalCount.set(response.totalCount);
          this.status.set('loaded');
          // Data can shrink while we sit on a late page (rows deleted elsewhere).
          // Move back to the last real page; the effect then fetches it.
          if (this.page() > this.totalPages()) {
            this.page.set(this.totalPages());
          }
        },
        error: (error: HttpErrorResponse) => {
          this.errorMessage.set(describeHttpError(error));
          this.status.set('error');
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }

  select(id: number): void {
    this.selectedId.set(id);
  }

  closeDetail(): void {
    this.selectedId.set(null);
  }

  previous(): void {
    this.page.update((current) => Math.max(1, current - 1));
  }

  next(): void {
    if (this.hasNext()) {
      this.page.update((current) => current + 1);
    }
  }

  changePageSize(size: number): void {
    // Back to page 1: page 5 of size 5 does not exist when the size becomes 25.
    this.pageSize.set(size);
    this.page.set(1);
  }

  retry(): void {
    // Signals skip equal values, so re-setting page would not re-run the effect. A counter the effect reads does.
    this.retryCount.update((count) => count + 1);
  }
}
