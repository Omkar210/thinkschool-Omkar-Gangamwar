// Diagnosis only: same request as perf/load-test.js, but the body is not parsed (status check only).
import http from 'k6/http';
import { check } from 'k6';
const BASE_URL = __ENV.BASE_URL || 'http://localhost:5290';
export const options = { vus: Number(__ENV.VUS || 10), duration: __ENV.DURATION || '60s' };
export default function () {
  const r = http.get(`${BASE_URL}${__ENV.ENDPOINT}`, { timeout: '60s' });
  check(r, { 'status is 200': (x) => x.status === 200 });
}
