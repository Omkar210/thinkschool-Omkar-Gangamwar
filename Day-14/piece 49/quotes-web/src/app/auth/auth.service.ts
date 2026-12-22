import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';

// Mirrors QuotesApi/Contracts/AuthContracts.cs LoginResponse (snake_case on the wire).
interface LoginResponse {
  access_token: string;
  refresh_token: string;
  expires_in: number;
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);

  // Kept in memory only: nothing is written to localStorage, so a page reload signs you out.
  private readonly accessToken = signal<string | null>(null);
  readonly token = this.accessToken.asReadonly();
  readonly isSignedIn = computed(() => this.accessToken() !== null);

  login(email: string, password: string): Observable<LoginResponse> {
    return this.http
      .post<LoginResponse>('/api/auth/login', { email, password })
      .pipe(tap((response) => this.accessToken.set(response.access_token)));
  }

  signOut(): void {
    this.accessToken.set(null);
  }
}
