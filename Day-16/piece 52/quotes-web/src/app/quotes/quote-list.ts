import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Quote } from './quote.models';
import { ApiError } from '../core/api-error';
import { QuoteService } from './quote.service';

type LoadStatus = 'loading' | 'loaded' | 'error';

@Component({
  selector: 'app-quote-list',
  imports: [RouterLink],
  templateUrl: './quote-list.html',
  styleUrl: './quote-list.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteList {
  private readonly quoteService = inject(QuoteService);

  readonly pageSizeOptions = [5, 10, 25];

  private readonly router = inject(Router);

  // The URL is the source of truth: /quotes?page=2&size=10. So Back, reload and a shared link
  // all show the same page. The router fills these two inputs from the query string.
  readonly pageParam = input<string | undefined>(undefined, { alias: 'page' });
  readonly sizeParam = input<string | undefined>(undefined, { alias: 'size' });

  // A query string is typed by anyone, so a bad value falls back to the default.
  readonly page = computed(() => {
    const page = Number(this.pageParam() ?? 1);
    return Number.isSafeInteger(page) && page >= 1 ? page : 1;
  });
  readonly pageSize = computed(() => {
    const size = Number(this.sizeParam());
    return this.pageSizeOptions.includes(size) ? size : this.pageSizeOptions[0];
  });

  // State that comes back from the API.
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

      // Coming back from a detail screen: show the rows at once and refresh them quietly.
      const cached = this.quoteService.cachedPage(page, size);
      if (cached) {
        this.quotes.set(cached.items);
        this.totalCount.set(cached.totalCount);
      }
      this.status.set(cached ? 'loaded' : 'loading');
      const subscription = this.quoteService.getPage(page, size).subscribe({
        next: (response) => {
          this.quotes.set(response.items);
          this.totalCount.set(response.totalCount);
          this.status.set('loaded');
          // Data can shrink while we sit on a late page (rows deleted elsewhere).
          // Move back to the last real page; the effect then fetches it.
          if (this.page() > this.totalPages()) {
            this.goTo(this.totalPages(), this.pageSize(), true);
          }
        },
        error: (error: ApiError) => {
          this.errorMessage.set(error.message);
          this.status.set('error');
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }

  previous(): void {
    this.goTo(Math.max(1, this.page() - 1), this.pageSize());
  }

  next(): void {
    if (this.hasNext()) {
      this.goTo(this.page() + 1, this.pageSize());
    }
  }

  changePageSize(size: number): void {
    // Back to page 1: page 5 of size 5 does not exist when the size becomes 25.
    this.goTo(1, size);
  }

  private goTo(page: number, size: number, replaceUrl = false): void {
    this.router.navigate(['/quotes'], { queryParams: { page, size }, replaceUrl });
  }

  retry(): void {
    // Signals skip equal values, so re-setting page would not re-run the effect. A counter the effect reads does.
    this.retryCount.update((count) => count + 1);
  }
}
