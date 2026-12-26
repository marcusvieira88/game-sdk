import { existsSync, mkdirSync, writeFileSync } from 'fs';
import { join } from 'path';
import {
  bone,
  Canvas,
  circle,
  ellipse,
  heart,
  hex,
  Rgb,
  roundRect,
  Sdf,
  star,
  subtract,
  union,
} from './raster';

/**
 * Artwork for the fictional demo advertisers. Ads contain no text in the image:
 * the SDK renders title / body / call-to-action from the ad JSON.
 *
 * Every advertiser has an "icon" (400×400, used by banners) and a "hero" (1200×600,
 * used by interstitial and rewarded ads).
 */
type Painter = (c: Canvas, w: number, h: number) => void;

const W = hex('#FFFFFF');

function sparkles(
  c: Canvas,
  w: number,
  h: number,
  color: Rgb,
  seed: number,
  n = 7,
) {
  let s = seed;
  const rnd = () => (s = (s * 9301 + 49297) % 233280) / 233280;
  for (let i = 0; i < n; i++) {
    const x = rnd() * w,
      y = rnd() * h * 0.9,
      r = (0.02 + rnd() * 0.025) * Math.min(w, h);
    c.fill(star(x, y, r, 0.5), color, 0.55);
  }
}

const designs: Record<string, Painter> = {
  // Dog food: a bowl full of kibble with a bone.
  'crunchy-paws': (c, w, h) => {
    c.verticalGradient(hex('#FFB347'), hex('#FF7A3D'));
    sparkles(c, w, h, W, 3);
    const s = Math.min(w, h);
    const cx = w * 0.5,
      cy = h * 0.62;
    for (let i = 0; i < 9; i++) {
      const a = (i / 9) * Math.PI;
      c.shape(
        circle(
          cx - Math.cos(a) * s * 0.26,
          cy - s * 0.06 - Math.sin(a) * s * 0.1,
          s * 0.07,
        ),
        hex('#A0612F'),
        s * 0.012,
      );
    }
    const bowl = subtract(
      ellipse(cx, cy, s * 0.4, s * 0.26),
      roundRect(cx, cy - s * 0.3, s * 0.5, s * 0.3, 1),
    );
    c.shape(bowl, hex('#E84855'), s * 0.015);
    c.fill(ellipse(cx, cy + s * 0.09, s * 0.3, s * 0.04), hex('#FF8C94'), 0.7);
    c.shape(
      bone(cx + s * 0.32, cy - s * 0.3, s * 0.36, s * 0.13),
      hex('#FFF4E0'),
      s * 0.012,
    );
  },
  // Toy shop: bouncing balls and a frisbee.
  'fetch-fun': (c, w, h) => {
    c.verticalGradient(hex('#6EC6FF'), hex('#3A86FF'));
    sparkles(c, w, h, W, 7);
    const s = Math.min(w, h);
    const ball = (x: number, y: number, r: number) => {
      c.shape(circle(x, y, r), hex('#C6F432'), s * 0.012);
      const inBall = circle(x, y, r * 0.97);
      const seam =
        (sx: number): Sdf =>
        (px, py) =>
          Math.max(
            subtract(circle(sx, y, r), circle(sx, y, r * 0.88))(px, py),
            inBall(px, py),
          );
      c.fill(seam(x - r * 1.2), W);
      c.fill(seam(x + r * 1.2), W);
    };
    c.shape(
      ellipse(w * 0.3, h * 0.55, s * 0.26, s * 0.1),
      hex('#FF5D8F'),
      s * 0.014,
    );
    c.fill(ellipse(w * 0.3, h * 0.53, s * 0.16, s * 0.05), hex('#FF9EBB'));
    ball(w * 0.62, h * 0.45, s * 0.2);
    ball(w * 0.82, h * 0.7, s * 0.11);
  },
  // Puzzle game: a grid of colourful tiles.
  'puzzle-pond': (c, w, h) => {
    c.verticalGradient(hex('#2EC4B6'), hex('#118AB2'));
    const s = Math.min(w, h);
    const colors = [
      '#FFD166',
      '#EF476F',
      '#06D6A0',
      '#FFFFFF',
      '#9B5DE5',
      '#F15BB5',
    ];
    const n = 4,
      tile = s * 0.17,
      gap = s * 0.03;
    const total = n * tile + (n - 1) * gap;
    for (let r = 0; r < n; r++)
      for (let q = 0; q < n; q++) {
        if ((r + q * 2) % 5 === 4) continue;
        const x = w / 2 - total / 2 + q * (tile + gap) + tile / 2;
        const y = h / 2 - total / 2 + r * (tile + gap) + tile / 2;
        c.shape(
          roundRect(x, y, tile / 2, tile / 2, tile * 0.22),
          hex(colors[(r * 3 + q) % colors.length]),
          s * 0.01,
        );
      }
    sparkles(c, w, h, W, 11, 5);
  },
  // Treats: bones and hearts.
  'tail-waggers': (c, w, h) => {
    c.verticalGradient(hex('#FFC2D4'), hex('#FF7AA2'));
    const s = Math.min(w, h);
    c.shape(heart(w * 0.5, h * 0.5, s * 0.5), hex('#E63962'), s * 0.014);
    c.fill(heart(w * 0.46, h * 0.44, s * 0.16), hex('#FF8FAB'), 0.8);
    c.shape(
      bone(w * 0.24, h * 0.3, s * 0.3, s * 0.11),
      hex('#FFF4E0'),
      s * 0.012,
    );
    c.shape(
      bone(w * 0.78, h * 0.74, s * 0.3, s * 0.11),
      hex('#FFF4E0'),
      s * 0.012,
    );
    sparkles(c, w, h, W, 5, 6);
  },
  // Runner game: night sky, moon and mountains.
  'sky-sprint': (c, w, h) => {
    c.verticalGradient(hex('#3A0CA3'), hex('#7209B7'));
    sparkles(c, w, h, hex('#FFE66D'), 2, 14);
    const s = Math.min(w, h);
    c.fill(circle(w * 0.78, h * 0.28, s * 0.14), hex('#FFE66D'));
    c.fill(circle(w * 0.8, h * 0.26, s * 0.2), hex('#FFE66D'), 0.15);
    const mountain = (x: number, peak: number, half: number, color: string) =>
      c.shape(
        (px, py) => {
          // signed distance to the mountain's slopes: negative below them (inside)
          const k = peak / half;
          return (h - peak + k * Math.abs(px - x) - py) / Math.sqrt(1 + k * k);
        },
        hex(color),
        0,
      );
    mountain(w * 0.25, h * 0.55, w * 0.35, '#4CC9F0');
    mountain(w * 0.6, h * 0.42, w * 0.32, '#4361EE');
    c.shape(
      union(
        circle(w * 0.45, h * 0.62, s * 0.06),
        roundRect(w * 0.45, h * 0.72, s * 0.04, s * 0.08, s * 0.03),
      ),
      hex('#F72585'),
      s * 0.01,
    );
  },
  // Dog beds: a cosy round bed with a pillow.
  'cozy-kennel': (c, w, h) => {
    c.verticalGradient(hex('#F6E7CB'), hex('#E7C9A0'));
    const s = Math.min(w, h);
    c.fill(
      ellipse(w * 0.5, h * 0.78, s * 0.42, s * 0.06),
      hex('#B98B5E'),
      0.35,
    );
    c.shape(
      ellipse(w * 0.5, h * 0.62, s * 0.42, s * 0.2),
      hex('#8E5A3C'),
      s * 0.014,
    );
    c.shape(
      ellipse(w * 0.5, h * 0.58, s * 0.32, s * 0.12),
      hex('#F4A261'),
      s * 0.01,
    );
    c.shape(
      roundRect(w * 0.5, h * 0.5, s * 0.16, s * 0.07, s * 0.06),
      hex('#FFFFFF'),
      s * 0.01,
    );
    for (let i = 0; i < 3; i++)
      c.fill(
        heart(w * (0.3 + i * 0.2), h * 0.2, s * 0.08),
        hex('#E76F51'),
        0.7,
      );
  },
  // Match-3 bakery game: a big cupcake in a cloud of bubbles.
  'bubble-bakery': (c, w, h) => {
    c.verticalGradient(hex('#FFD6E8'), hex('#FF8FB8'));
    const s = Math.min(w, h);
    const cx = w * 0.5,
      cy = h * 0.56;
    // bubbles
    const bubbles: Array<[number, number, number]> = [
      [0.16, 0.3, 0.08],
      [0.82, 0.22, 0.06],
      [0.88, 0.62, 0.09],
      [0.1, 0.72, 0.05],
      [0.3, 0.14, 0.04],
    ];
    for (const [bx, by, br] of bubbles) {
      c.fill(circle(w * bx, h * by, s * br), W, 0.35);
      c.fill(
        circle(w * bx - s * br * 0.35, h * by - s * br * 0.35, s * br * 0.25),
        W,
        0.8,
      );
    }
    // wrapper: a trapezoid built from a rounded box minus two slanted cuts
    const wrapper = (px: number, py: number) => {
      const top = cy + s * 0.02,
        bottom = cy + s * 0.3;
      const t = Math.min(1, Math.max(0, (py - top) / (bottom - top)));
      const half = s * (0.26 - 0.06 * t);
      return Math.max(
        Math.abs(px - cx) - half,
        Math.max(top - py, py - bottom),
      );
    };
    c.shape(wrapper, hex('#7BDFF2'), s * 0.014);
    for (let i = -2; i <= 2; i++)
      c.fill(
        roundRect(
          cx + i * s * 0.09,
          cy + s * 0.16,
          s * 0.012,
          s * 0.12,
          s * 0.01,
        ),
        hex('#4CC3D9'),
        0.8,
      );
    // frosting swirl
    c.shape(
      ellipse(cx, cy - s * 0.02, s * 0.3, s * 0.11),
      hex('#FFF4F8'),
      s * 0.014,
    );
    c.shape(
      ellipse(cx, cy - s * 0.12, s * 0.22, s * 0.09),
      hex('#FFF4F8'),
      s * 0.014,
    );
    c.shape(
      ellipse(cx, cy - s * 0.21, s * 0.13, s * 0.07),
      hex('#FFF4F8'),
      s * 0.014,
    );
    // sprinkles and cherry
    const sprinkle = ['#FF5D8F', '#FFD166', '#06D6A0', '#9B5DE5'];
    for (let i = 0; i < 8; i++)
      c.fill(
        roundRect(
          cx + Math.cos(i * 2.1) * s * 0.18,
          cy - s * 0.05 - Math.abs(Math.sin(i * 1.7)) * s * 0.16,
          s * 0.018,
          s * 0.007,
          s * 0.006,
        ),
        hex(sprinkle[i % 4]),
      );
    c.shape(
      circle(cx + s * 0.02, cy - s * 0.31, s * 0.055),
      hex('#E63946'),
      s * 0.012,
    );
    c.fill(circle(cx, cy - s * 0.33, s * 0.015), W, 0.8);
  },
  // Idle space-farming game: a little planet with a sprout and a ring.
  'galaxy-gardens': (c, w, h) => {
    c.verticalGradient(hex('#10194A'), hex('#2B2D7C'));
    sparkles(c, w, h, hex('#FFFFFF'), 9, 16);
    const s = Math.min(w, h);
    const cx = w * 0.5,
      cy = h * 0.56;
    const ring = subtract(
      ellipse(cx, cy + s * 0.02, s * 0.42, s * 0.11),
      ellipse(cx, cy + s * 0.02, s * 0.34, s * 0.07),
    );
    // back half of the ring, then the planet, then the front half
    c.fill(
      (px, py) => Math.max(ring(px, py), py - (cy + s * 0.02)),
      hex('#D9A93E'),
    );
    c.shape(circle(cx, cy, s * 0.24), hex('#3DDC97'), s * 0.014);
    c.fill(circle(cx - s * 0.08, cy - s * 0.06, s * 0.07), hex('#2BB37A'), 0.9);
    c.fill(circle(cx + s * 0.1, cy + s * 0.08, s * 0.05), hex('#2BB37A'), 0.9);
    c.shape(
      (px, py) => Math.max(ring(px, py), cy + s * 0.02 - py),
      hex('#FFD166'),
      s * 0.01,
    );
    // sprout on top
    c.shape(
      roundRect(cx, cy - s * 0.3, s * 0.014, s * 0.08, s * 0.01),
      hex('#2BB37A'),
      s * 0.008,
    );
    c.shape(
      ellipse(cx - s * 0.07, cy - s * 0.38, s * 0.07, s * 0.035),
      hex('#7CF29C'),
      s * 0.01,
    );
    c.shape(
      ellipse(cx + s * 0.07, cy - s * 0.4, s * 0.07, s * 0.035),
      hex('#7CF29C'),
      s * 0.01,
    );
    // a tiny moon
    c.shape(circle(w * 0.8, h * 0.22, s * 0.06), hex('#C8B6FF'), s * 0.01);
  },
};

export const ADVERTISER_ART = Object.keys(designs);

/** Writes `<slug>-icon.png` and `<slug>-hero.png` for every advertiser (skips existing files unless forced). */
export function generateCreatives(dir: string, force = false): string[] {
  mkdirSync(dir, { recursive: true });
  const written: string[] = [];
  for (const [slug, paint] of Object.entries(designs)) {
    for (const [kind, w, h] of [
      ['icon', 400, 400],
      ['hero', 1200, 600],
    ] as const) {
      const file = join(dir, `${slug}-${kind}.png`);
      if (!force && existsSync(file)) continue;
      const c = new Canvas(w, h);
      paint(c, w, h);
      writeFileSync(file, c.toPng());
      written.push(file);
    }
  }
  return written;
}

// `npm run creatives` regenerates everything
if (require.main === module) {
  const out = join(__dirname, '..', '..', 'public', 'creatives');
  console.log(generateCreatives(out, true).join('\n'));
}
