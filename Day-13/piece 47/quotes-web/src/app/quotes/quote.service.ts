import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { QuotePage } from './quote.models';

@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);

  // GET /api/quotes?page=1&size=10 (anonymous endpoint in Week-1 API).
  // HttpParams encodes the values, so nothing is glued into the URL by hand.
  getPage(page: number, size: number): Observable<QuotePage> {
    const params = new HttpParams().set('page', page).set('size', size);
    return this.http.get<QuotePage>('/api/quotes', { params });
  }
}
