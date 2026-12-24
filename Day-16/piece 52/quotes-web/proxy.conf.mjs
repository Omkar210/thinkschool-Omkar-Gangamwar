// Dev-server proxy to the Week-1 API.
export default {
  '/api': {
    // QUOTES_API_URL lets a second API instance be used (tests, another port).
    target: process.env['QUOTES_API_URL'] ?? 'http://localhost:5282',
    secure: false,
    // Left alone, the dev server answers 500 when the API is not running, which looks like a
    // bug inside the API and is (correctly) not retried. A real gateway answers 502.
    configure: (proxy) => {
      proxy.on('error', (_error, _request, response) => {
        if (!response.headersSent) {
          response.writeHead(502).end();
        }
      });
    },
  },
};
