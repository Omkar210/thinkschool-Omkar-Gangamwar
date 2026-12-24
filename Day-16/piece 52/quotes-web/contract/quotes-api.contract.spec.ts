// Characterization test: records what the Week-1 QuotesApi (Day-12/piece 46) really sends.
// The Angular code is written against these facts. If the API changes one, this turns red.
//
// Run (API on :5282): CONTRACT_EMAIL=... CONTRACT_PASSWORD=... npm run test:contract
// The signed-in tests create one quote, so point the API at a disposable database.
import { beforeAll, describe, expect, it } from 'vitest';

const API = process.env['QUOTES_API_URL'] ?? 'http://localhost:5282';
const EMAIL = process.env['CONTRACT_EMAIL'];
const PASSWORD = process.env['CONTRACT_PASSWORD'];
const VALIDATION_TITLE = 'One or more validation errors occurred.';

describe('anonymous reads', () => {
  it('GET /api/quotes?page=N&size=N returns { page, size, totalCount, items }', async () => {
    const response = await fetch(`${API}/api/quotes?page=1&size=2`);
    const body = await response.json();

    expect(response.status).toBe(200);
    expect(response.headers.get('content-type')).toContain('application/json');
    expect(Object.keys(body).sort()).toEqual(['items', 'page', 'size', 'totalCount']);
    expect(body).toMatchObject({ page: 1, size: 2 });
    expect(Array.isArray(body.items)).toBe(true);
  });

  it('a bad page and size is a 400 ValidationProblemDetails keyed by parameter', async () => {
    const response = await fetch(`${API}/api/quotes?page=0&size=101`);
    const body = await response.json();

    expect(response.status).toBe(400);
    expect(response.headers.get('content-type')).toContain('application/problem+json');
    expect(body).toMatchObject({
      title: VALIDATION_TITLE,
      status: 400,
      errors: {
        page: ['Page must be at least 1.'],
        size: ['Size must be between 1 and 100.'],
      },
    });
  });

  it('a value that cannot be bound is a 400 ProblemDetails with NO errors object', async () => {
    const response = await fetch(`${API}/api/quotes?page=abc`);
    const body = await response.json();

    expect(response.status).toBe(400);
    expect(body.title).toBe('The request could not be read.');
    expect(body.errors).toBeUndefined();
  });

  it('a missing quote is a 404 with an EMPTY body', async () => {
    const response = await fetch(`${API}/api/quotes/999999`);

    expect(response.status).toBe(404);
    expect(await response.text()).toBe('');
  });

  it('creating without a token is a 401 with an EMPTY body', async () => {
    const response = await fetch(`${API}/api/quotes`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ author: 'Ada', text: 'Hello' }),
    });

    expect(response.status).toBe(401);
    expect(await response.text()).toBe('');
  });
});

describe.skipIf(!EMAIL || !PASSWORD)('signed in', () => {
  let token = '';

  const post = (body: unknown) =>
    fetch(`${API}/api/quotes`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
      body: JSON.stringify(body),
    });

  beforeAll(async () => {
    const response = await fetch(`${API}/api/auth/login`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email: EMAIL, password: PASSWORD }),
    });
    expect(response.status).toBe(200);
    token = (await response.json()).access_token;
    expect(token).toBeTruthy();
  });

  it('POST returns 201 with { id, author, text }, trimmed, and the list returns that shape', async () => {
    const response = await post({ author: '  Ada  ', text: '  Contract quote  ' });
    const created = await response.json();

    expect(response.status).toBe(201);
    expect(Object.keys(created).sort()).toEqual(['author', 'id', 'text']);
    expect(created).toMatchObject({ author: 'Ada', text: 'Contract quote' });
    expect(response.headers.get('location')).toBe(`/api/quotes/${created.id}`);

    const page = await (await fetch(`${API}/api/quotes?page=1&size=100`)).json();
    expect(page.items.length).toBeGreaterThan(0);
    expect(Object.keys(page.items[0]).sort()).toEqual(['author', 'id', 'text']);
  });

  it('empty and unknown fields are a 400 keyed "author" and "text"', async () => {
    const response = await post({ authorName: 'Ada', body: 'Hello' });
    const body = await response.json();

    expect(response.status).toBe(400);
    expect(body).toMatchObject({
      title: VALIDATION_TITLE,
      errors: { author: ['Author is required.'], text: ['Quote text is required.'] },
    });
  });
});
