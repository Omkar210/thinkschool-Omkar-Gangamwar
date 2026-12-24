import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { ViewTransitionInfo, provideRouter, withComponentInputBinding, withViewTransitions } from '@angular/router';
import { routes } from './app.routes';
import { appInterceptors } from './core/interceptors';

// Changing only ?page= stays on the same screen, so it should not animate.
function skipWhenOnlyQueryChanges({ transition, from, to }: ViewTransitionInfo): void {
  if (pathOf(from) === pathOf(to)) {
    transition.skipTransition();
  }
}

function pathOf(snapshot: ViewTransitionInfo['from']): string {
  const segments: string[] = [];
  for (let route = snapshot.firstChild; route !== null; route = route.firstChild) {
    segments.push(...route.url.map((segment) => segment.path));
  }
  return segments.join('/');
}

// No zone.js and no provideZoneChangeDetection: Angular 21 is zoneless by default.
// Change detection runs when a signal read by a template changes, not after every async event.
export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(withInterceptors(appInterceptors)),
    provideRouter(
      routes,
      // Route and query parameters arrive in the component as inputs.
      withComponentInputBinding(),
      // Wraps each navigation in the browser's View Transitions API, where it exists.
      // The first load has no previous screen to animate from.
      withViewTransitions({ skipInitialTransition: true, onViewTransitionCreated: skipWhenOnlyQueryChanges }),
    ),
  ],
};
