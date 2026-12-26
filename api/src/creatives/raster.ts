import { deflateSync } from 'zlib';

/**
 * Minimal anti-aliased rasteriser (signed distance fields) and PNG encoder,
 * used to generate the demo ad artwork without any image dependency.
 */
export type Rgb = [number, number, number];
export type Sdf = (x: number, y: number) => number;

export const hex = (h: string): Rgb => {
  const n = parseInt(h.replace('#', ''), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
};

const clamp01 = (v: number) => (v < 0 ? 0 : v > 1 ? 1 : v);
const len = (x: number, y: number) => Math.sqrt(x * x + y * y);

export class Canvas {
  readonly px: Float32Array;

  constructor(
    readonly w: number,
    readonly h: number,
  ) {
    this.px = new Float32Array(w * h * 3);
  }

  verticalGradient(top: Rgb, bottom: Rgb): this {
    for (let y = 0; y < this.h; y++) {
      const t = y / (this.h - 1);
      for (let x = 0; x < this.w; x++) {
        const i = (y * this.w + x) * 3;
        for (let c = 0; c < 3; c++)
          this.px[i + c] = top[c] + (bottom[c] - top[c]) * t;
      }
    }
    return this;
  }

  /** Fills the area where sdf < 0 (pixels), with 1px anti-aliasing. bbox limits the scan. */
  fill(
    sdf: Sdf,
    color: Rgb,
    alpha = 1,
    bbox?: [number, number, number, number],
  ): this {
    const [x0, y0, x1, y1] = bbox ?? [0, 0, this.w, this.h];
    const xs = Math.max(0, Math.floor(x0)),
      ys = Math.max(0, Math.floor(y0));
    const xe = Math.min(this.w, Math.ceil(x1)),
      ye = Math.min(this.h, Math.ceil(y1));
    for (let y = ys; y < ye; y++) {
      for (let x = xs; x < xe; x++) {
        const cov = clamp01(0.5 - sdf(x + 0.5, y + 0.5)) * alpha;
        if (cov <= 0) continue;
        const i = (y * this.w + x) * 3;
        for (let c = 0; c < 3; c++)
          this.px[i + c] += (color[c] - this.px[i + c]) * cov;
      }
    }
    return this;
  }

  /** Cartoon style: dark outline of `stroke` px, then the fill. */
  shape(
    sdf: Sdf,
    color: Rgb,
    stroke = 6,
    ink: Rgb = [58, 40, 30],
    bbox?: [number, number, number, number],
  ): this {
    if (stroke > 0) this.fill((x, y) => sdf(x, y) - stroke, ink, 1, bbox);
    return this.fill(sdf, color, 1, bbox);
  }

  toPng(): Buffer {
    const raw = Buffer.alloc((this.w * 3 + 1) * this.h);
    for (let y = 0; y < this.h; y++) {
      raw[y * (this.w * 3 + 1)] = 0; // filter: none
      for (let x = 0; x < this.w; x++) {
        const i = (y * this.w + x) * 3;
        const o = y * (this.w * 3 + 1) + 1 + x * 3;
        raw[o] = Math.round(clamp01(this.px[i] / 255) * 255);
        raw[o + 1] = Math.round(clamp01(this.px[i + 1] / 255) * 255);
        raw[o + 2] = Math.round(clamp01(this.px[i + 2] / 255) * 255);
      }
    }
    const ihdr = Buffer.alloc(13);
    ihdr.writeUInt32BE(this.w, 0);
    ihdr.writeUInt32BE(this.h, 4);
    ihdr[8] = 8; // bit depth
    ihdr[9] = 2; // colour type RGB
    return Buffer.concat([
      Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
      chunk('IHDR', ihdr),
      chunk('IDAT', deflateSync(raw, { level: 9 })),
      chunk('IEND', Buffer.alloc(0)),
    ]);
  }
}

const CRC_TABLE = (() => {
  const t = new Uint32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    t[n] = c >>> 0;
  }
  return t;
})();

function crc32(buf: Buffer): number {
  let c = 0xffffffff;
  for (const b of buf) c = CRC_TABLE[(c ^ b) & 255] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}

function chunk(type: string, data: Buffer): Buffer {
  const len = Buffer.alloc(4);
  len.writeUInt32BE(data.length);
  const td = Buffer.concat([Buffer.from(type, 'ascii'), data]);
  const crc = Buffer.alloc(4);
  crc.writeUInt32BE(crc32(td));
  return Buffer.concat([len, td, crc]);
}

// ------------------------------------------------------------------ SDF shapes (pixel units, y down)

export const circle =
  (cx: number, cy: number, r: number): Sdf =>
  (x, y) =>
    len(x - cx, y - cy) - r;

export const ellipse =
  (cx: number, cy: number, rx: number, ry: number): Sdf =>
  (x, y) =>
    (len((x - cx) / rx, (y - cy) / ry) - 1) * Math.min(rx, ry);

export const roundRect =
  (cx: number, cy: number, hw: number, hh: number, r: number): Sdf =>
  (x, y) => {
    const qx = Math.abs(x - cx) - (hw - r);
    const qy = Math.abs(y - cy) - (hh - r);
    return (
      len(Math.max(qx, 0), Math.max(qy, 0)) + Math.min(Math.max(qx, qy), 0) - r
    );
  };

export const union =
  (...s: Sdf[]): Sdf =>
  (x, y) =>
    Math.min(...s.map((f) => f(x, y)));
export const subtract =
  (a: Sdf, b: Sdf): Sdf =>
  (x, y) =>
    Math.max(a(x, y), -b(x, y));

/** Dog bone lying horizontally. */
export const bone = (cx: number, cy: number, w: number, h: number): Sdf => {
  const r = h * 0.42;
  return union(
    roundRect(cx, cy, w / 2 - r, h * 0.22, h * 0.2),
    circle(cx - w / 2 + r, cy - h * 0.25, r),
    circle(cx - w / 2 + r, cy + h * 0.25, r),
    circle(cx + w / 2 - r, cy - h * 0.25, r),
    circle(cx + w / 2 - r, cy + h * 0.25, r),
  );
};

/** Heart centred at (cx, cy), roughly `size` wide. */
export const heart =
  (cx: number, cy: number, size: number): Sdf =>
  (x, y) => {
    // iq's sdHeart: origin at the bottom tip, y up, unit size
    const px = Math.abs((x - cx) / size);
    const py = (cy + size * 0.5 - y) / size;
    const dot2 = (a: number, b: number) => a * a + b * b;
    let d: number;
    if (py + px > 1) d = Math.sqrt(dot2(px - 0.25, py - 0.75)) - Math.SQRT2 / 4;
    else {
      const m = 0.5 * Math.max(px + py, 0);
      d =
        Math.sqrt(Math.min(dot2(px, py - 1), dot2(px - m, py - m))) *
        Math.sign(px - py);
    }
    return d * size;
  };

/** Five-pointed star (iq's sdStar5), pointing up. */
export const star =
  (cx: number, cy: number, r: number, inner = 0.45): Sdf =>
  (x, y) => {
    const k1x = 0.809016994375,
      k1y = -0.587785252292;
    const k2x = -k1x,
      k2y = k1y;
    let px = Math.abs(x - cx);
    let py = cy - y;
    let d = 2 * Math.max(k1x * px + k1y * py, 0);
    px -= d * k1x;
    py -= d * k1y;
    d = 2 * Math.max(k2x * px + k2y * py, 0);
    px -= d * k2x;
    py -= d * k2y;
    px = Math.abs(px);
    py -= r;
    const bax = inner * -k1y,
      bay = inner * k1x - 1;
    const h = Math.min(
      Math.max((px * bax + py * bay) / (bax * bax + bay * bay), 0),
      r,
    );
    return len(px - bax * h, py - bay * h) * Math.sign(py * bax - px * bay);
  };
