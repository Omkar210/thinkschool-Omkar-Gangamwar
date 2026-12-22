import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { Quote, QuotePage } from './quote.models';

@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);

  // Goes up by one after every successful create, so the list knows to reload.
  private readonly changeCount = signal(0);
  readonly changes = this.changeCount.asReadonly();

  // GET /api/quotes?page=1&size=10 (anonymous endpoint in Week-1 API).
  // HttpParams encodes the values, so nothing is glued into the URL by hand.
  getPage(page: number, size: number): Observable<QuotePage> {
    const params = new HttpParams().set('page', page).set('size', size);
    return this.http.get<QuotePage>('/api/quotes', { params });
  }

  // GET /api/quotes/{id}: 200 with { id, author, text }, or 404 when the id does not exist.
  getById(id: number): Observable<Quote> {
    return this.http.get<Quote>(`/api/quotes/${id}`);
  }

  // POST /api/quotes with { author, text }. Needs a Bearer token (quotes.write scope).
  // 201 with the new { id, author, text }, 400 ValidationProblem { errors: { author?, text? } },
  // 401 without a valid token, 403 without the scope.
  create(author: string, text: string): Observable<Quote> {
    return this.http
      .post<Quote>('/api/quotes', { author, text })
      .pipe(tap(() => this.changeCount.update((count) => count + 1)));
  }
}
