import { createHmac, randomUUID, timingSafeEqual } from 'crypto';

/** Prefixed random id, e.g. `imp_3f2a...`. */
export function newId(prefix: string): string {
  return `${prefix}_${randomUUID().replace(/-/g, '')}`;
}

/** Compares "1.2.3" style versions. Returns <0, 0 or >0. Pre-release suffixes are ignored. */
export function compareSemver(a: string, b: string): number {
  const pa = a
    .split('-')[0]
    .split('.')
    .map((n) => parseInt(n, 10) || 0);
  const pb = b
    .split('-')[0]
    .split('.')
    .map((n) => parseInt(n, 10) || 0);
  for (let i = 0; i < 3; i++) {
    const d = (pa[i] ?? 0) - (pb[i] ?? 0);
    if (d !== 0) return d;
  }
  return 0;
}

/** HMAC-SHA256 signature for postbacks: `sha256=<hex>` over `${timestamp}.${body}`. */
export function signPayload(
  secret: string,
  timestamp: string,
  body: string,
): string {
  return (
    'sha256=' +
    createHmac('sha256', secret).update(`${timestamp}.${body}`).digest('hex')
  );
}

export function verifySignature(
  secret: string,
  timestamp: string,
  body: string,
  signature: string,
): boolean {
  const expected = Buffer.from(signPayload(secret, timestamp, body));
  const given = Buffer.from(signature ?? '');
  return expected.length === given.length && timingSafeEqual(expected, given);
}

/** Picks one item with probability proportional to its weight. `rand` is in [0, 1). */
export function pickWeighted<T>(
  items: T[],
  weight: (t: T) => number,
  rand: number = Math.random(),
): T | null {
  const total = items.reduce((s, t) => s + Math.max(0, weight(t)), 0);
  if (items.length === 0 || total <= 0) return null;
  let r = rand * total;
  for (const item of items) {
    r -= Math.max(0, weight(item));
    if (r < 0) return item;
  }
  return items[items.length - 1];
}

export function addSeconds(d: Date, s: number): Date {
  return new Date(d.getTime() + s * 1000);
}
