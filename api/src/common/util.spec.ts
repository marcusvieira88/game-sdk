import {
  addSeconds,
  compareSemver,
  newId,
  pickWeighted,
  signPayload,
  verifySignature,
} from './util';

describe('util', () => {
  it('newId is prefixed and unique', () => {
    const a = newId('imp');
    expect(a).toMatch(/^imp_[0-9a-f]{32}$/);
    expect(newId('imp')).not.toEqual(a);
  });

  it.each([
    ['0.1.0', '0.1.0', 0],
    ['0.2.0', '0.1.9', 1],
    ['1.0.0', '0.99.99', 1],
    ['0.1.0', '0.1.1', -1],
    ['0.10.0', '0.9.0', 1],
  ])('compareSemver(%s, %s) = %d', (a, b, expected) => {
    expect(Math.sign(compareSemver(a, b))).toBe(expected);
  });

  it('signature round-trips and rejects tampering', () => {
    const sig = signPayload('secret', '1700000000', '{"a":1}');
    expect(sig).toMatch(/^sha256=[0-9a-f]{64}$/);
    expect(verifySignature('secret', '1700000000', '{"a":1}', sig)).toBe(true);
    expect(verifySignature('secret', '1700000000', '{"a":2}', sig)).toBe(false);
    expect(verifySignature('other', '1700000000', '{"a":1}', sig)).toBe(false);
    expect(verifySignature('secret', '1700000001', '{"a":1}', sig)).toBe(false);
    expect(verifySignature('secret', '1700000000', '{"a":1}', 'garbage')).toBe(
      false,
    );
  });

  it('pickWeighted respects weights and skips zero weights', () => {
    const items = [
      { id: 'a', w: 1 },
      { id: 'b', w: 0 },
      { id: 'c', w: 3 },
    ];
    expect(pickWeighted(items, (i) => i.w, 0)?.id).toBe('a');
    expect(pickWeighted(items, (i) => i.w, 0.24)?.id).toBe('a');
    expect(pickWeighted(items, (i) => i.w, 0.26)?.id).toBe('c');
    expect(pickWeighted(items, (i) => i.w, 0.999)?.id).toBe('c');
    expect(pickWeighted([], () => 1)).toBeNull();
    expect(pickWeighted([{ w: 0 }], (i) => i.w)).toBeNull();
  });

  it('addSeconds does not mutate', () => {
    const d = new Date('2026-01-01T00:00:00Z');
    expect(addSeconds(d, 90).toISOString()).toBe('2026-01-01T00:01:30.000Z');
    expect(d.toISOString()).toBe('2026-01-01T00:00:00.000Z');
  });
});
