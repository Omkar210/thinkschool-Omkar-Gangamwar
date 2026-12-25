// The API route is /api/quotes/{id:int}: a positive 32-bit integer. Anything else in the
// address bar ("abc", "0", "1.5", "99999999999") cannot exist, so it is not sent.
const MAX_INT32 = 2_147_483_647;

export function parseQuoteId(value: string): number | null {
  if (!/^[1-9][0-9]*$/.test(value)) {
    return null;
  }
  const id = Number(value);
  return id <= MAX_INT32 ? id : null;
}
