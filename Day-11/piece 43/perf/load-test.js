// Day 11 load test (k6). Every run uses the same settings, so runs are comparable.
//
// Fixed number of virtual users (VUS), each sending one request after another for DURATION.
// This is a "closed" model: if the server gets slower, fewer requests are sent, so the numbers
// to compare between runs are the latency percentiles, plus requests per second.
//
//   k6 run --summary-trend-stats="avg,med,p(90),p(95),p(99),max" load-test.js
//   k6 run -e VUS=10 -e DURATION=60s -e BASE_URL=http://localhost:5290 load-test.js
import http from 'k6/http';
import { check } from 'k6';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5290';
const PATH = __ENV.ENDPOINT || '/api/perf/authors-with-quotes?take=50';

export const options = {
  vus: Number(__ENV.VUS || 10),
  duration: __ENV.DURATION || '60s',
  // k6 stops waiting for a response after 60 s by default; make that explicit.
  noConnectionReuse: false,
};

export default function () {
  const response = http.get(`${BASE_URL}${PATH}`, { timeout: '60s' });

  // A fast wrong answer is not a win: check status and that the body is a JSON array of authors.
  check(response, {
    'status is 200': (r) => r.status === 200,
    'body is a non-empty author list': (r) => {
      const authors = r.json();
      return Array.isArray(authors) && authors.length > 0 && authors[0].quotes.length > 0;
    },
    // Optional (phase 4): the exact number of quotes the seed data should produce, so a "fast"
    // setup that returns less data than the slow one cannot sneak through.
    'quote count is as expected': (r) => {
      if (!__ENV.EXPECT_QUOTES) return true;
      const authors = r.json();
      return authors.reduce((sum, a) => sum + a.quotes.length, 0) === Number(__ENV.EXPECT_QUOTES);
    },
  });
}
