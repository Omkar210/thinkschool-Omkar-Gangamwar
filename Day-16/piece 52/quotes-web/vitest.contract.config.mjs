import { defineConfig } from 'vitest/config';

// Live tests against a running QuotesApi. Kept out of "ng test", which must not need a server.
export default defineConfig({
  test: { include: ['contract/**/*.spec.ts'], environment: 'node' },
});
