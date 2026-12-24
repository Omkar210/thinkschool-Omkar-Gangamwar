import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from './auth/auth.service';

// Only the frame. It imports no screen component, so none of them lands in the first download.
@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <nav aria-label="Main">
      <a routerLink="/quotes" routerLinkActive="active" ariaCurrentWhenActive="page" [routerLinkActiveOptions]="{ exact: true }">Quotes</a>
      <a routerLink="/quotes/new" routerLinkActive="active" ariaCurrentWhenActive="page">Add quote</a>
      @if (!auth.isSignedIn()) {
        <a routerLink="/sign-in" routerLinkActive="active" ariaCurrentWhenActive="page">Sign in</a>
      }
    </nav>
    <main>
      <router-outlet />
    </main>
  `,
})
export class App {
  protected readonly auth = inject(AuthService);
}
