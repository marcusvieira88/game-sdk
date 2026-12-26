import { NestExpressApplication } from '@nestjs/platform-express';
import { Test } from '@nestjs/testing';
import request from 'supertest';
import { App as Server } from 'supertest/types';

process.env.DB_PATH = ':memory:';
process.env.JWT_SECRET = 'test-secret';

import { AppModule } from '../src/app.module';
import { signPayload } from '../src/common/util';
import { configureApp } from '../src/main';

const APP_KEY = 'app_dogpark_dev';
const initBody = (installId: string, extra: Record<string, unknown> = {}) => ({
  installId,
  userId: 'player-1',
  platform: 'macos',
  sdkVersion: '0.1.0',
  consent: true,
  ...extra,
});

describe('Game SDK API (e2e)', () => {
  let app: NestExpressApplication;
  let http: Server;

  beforeAll(async () => {
    const moduleRef = await Test.createTestingModule({
      imports: [AppModule],
    }).compile();
    app = moduleRef.createNestApplication<NestExpressApplication>({
      rawBody: true,
    });
    configureApp(app);
    await app.init();
    http = app.getHttpServer();
  });

  afterAll(async () => {
    await app.close();
  });

  async function session(installId: string): Promise<string> {
    const res = await request(http)
      .post('/v1/init')
      .set('X-App-Key', APP_KEY)
      .send(initBody(installId))
      .expect(200);
    return res.body.sessionToken as string;
  }

  it('GET /health', async () => {
    await request(http)
      .get('/health')
      .expect(200)
      .expect((r) => expect(r.body.status).toBe('ok'));
  });

  describe('init', () => {
    it('returns a session and remote config', async () => {
      const res = await request(http)
        .post('/v1/init')
        .set('X-App-Key', APP_KEY)
        .send(initBody('i-init'))
        .expect(200);
      expect(res.body.sessionToken).toEqual(expect.any(String));
      expect(res.body.config.enabled).toBe(true);
      expect(res.body.config.placements.banner.enabled).toBe(true);
      expect(res.body.config.offerwall.enabled).toBe(true);
    });
    it('rejects unknown app keys', () =>
      request(http)
        .post('/v1/init')
        .set('X-App-Key', 'nope')
        .send(initBody('i'))
        .expect(401));
    it('validates the body', () =>
      request(http)
        .post('/v1/init')
        .set('X-App-Key', APP_KEY)
        .send(initBody('i', { platform: 'amiga' }))
        .expect(400));
    it('asks outdated SDKs to upgrade', () =>
      request(http)
        .post('/v1/init')
        .set('X-App-Key', APP_KEY)
        .send(initBody('i', { sdkVersion: '0.0.1' }))
        .expect(426));
  });

  describe('ads', () => {
    it('requires a session', () =>
      request(http).get('/v1/ads?placement=banner').expect(401));
    it('rejects unknown placements', async () => {
      const t = await session('i-ads-1');
      await request(http)
        .get('/v1/ads?placement=popup')
        .auth(t, { type: 'bearer' })
        .expect(400);
    });
    it('serves banners with a reachable creative, and no reward', async () => {
      const t = await session('i-ads-2');
      const res = await request(http)
        .get('/v1/ads?placement=banner')
        .auth(t, { type: 'bearer' })
        .expect(200);
      expect(res.body.impressionId).toMatch(/^imp_/);
      expect(res.body.reward).toBeNull();
      const path = new URL(res.body.imageUrl as string).pathname;
      await request(http)
        .get(path)
        .expect(200)
        .expect('Content-Type', /image\/png/);
    });
    it('returns 204 once every campaign hit its hourly cap', async () => {
      const t = await session('i-ads-cap');
      const codes: number[] = [];
      for (let i = 0; i < 26; i++) {
        codes.push(
          (
            await request(http)
              .get('/v1/ads?placement=interstitial')
              .auth(t, { type: 'bearer' })
          ).status,
        );
      }
      expect(codes.filter((c) => c === 200)).toHaveLength(24); // 6 campaigns x 4 per hour
      expect(codes.slice(-2)).toEqual([204, 204]);
    });
    it('caps each format separately: rotating banners never use up rewarded ads', async () => {
      const t = await session('i-ads-cap-format');
      for (let i = 0; i < 25; i++)
        await request(http)
          .get('/v1/ads?placement=banner')
          .auth(t, { type: 'bearer' });
      await request(http)
        .get('/v1/ads?placement=banner')
        .auth(t, { type: 'bearer' })
        .expect(204);
      await request(http)
        .get('/v1/ads?placement=rewarded')
        .auth(t, { type: 'bearer' })
        .expect(200);
    });
  });

  describe('offer wall', () => {
    const convert = (
      clickId: string,
      stepId: string,
      opts: { secret?: string; ts?: number } = {},
    ) => {
      const body = JSON.stringify({ clickId, stepId });
      const ts = String(opts.ts ?? Math.floor(Date.now() / 1000));
      return request(http)
        .post('/v1/offers/conversions')
        .set('Content-Type', 'application/json')
        .set('X-Timestamp', ts)
        .set(
          'X-Signature',
          signPayload(
            opts.secret ?? 'dev-conversion-secret-bubble-bakery',
            ts,
            body,
          ),
        )
        .send(body);
    };
    const start = async (t: string, offerId = 'ofr_bubble-bakery') =>
      (
        await request(http)
          .post(`/v1/offers/${offerId}/start`)
          .auth(t, { type: 'bearer' })
          .expect(200)
      ).body as { clickId: string; clickUrl: string };

    it('requires a session', () => request(http).get('/v1/offers').expect(401));

    it('lists three offers with goals, rewards and reachable artwork', async () => {
      const t = await session('i-ofr-list');
      const res = await request(http)
        .get('/v1/offers')
        .auth(t, { type: 'bearer' })
        .expect(200);
      expect(res.body.title).toEqual(expect.any(String));
      expect(res.body.offers).toHaveLength(3);
      const first = res.body.offers[0];
      expect(first).toEqual(
        expect.objectContaining({
          id: 'ofr_bubble-bakery',
          game: 'Bubble Bakery',
          status: 'new',
          rewardUnit: 'points',
          totalAmount: 3500,
          earnedAmount: 0,
        }),
      );
      expect(first.steps).toHaveLength(3);
      expect(
        (first.steps as Array<{ done: boolean }>).every((s) => !s.done),
      ).toBe(true);
      for (const url of [first.iconUrl, first.heroUrl])
        await request(http)
          .get(new URL(url as string).pathname)
          .expect(200)
          .expect('Content-Type', /image\/png/);
    });

    it('start is idempotent and returns a tracked store link', async () => {
      const t = await session('i-ofr-start');
      const a = await start(t);
      const b = await start(t);
      expect(a.clickId).toMatch(/^clk_/);
      expect(b.clickId).toBe(a.clickId);
      expect(a.clickUrl).toContain(
        `/store/ofr_bubble-bakery?click=${a.clickId}`,
      );
      await request(http)
        .post('/v1/offers/ofr_nope/start')
        .auth(t, { type: 'bearer' })
        .expect(404);
    });

    it('signed conversions pay each goal once, through the normal grant pipeline', async () => {
      const t = await session('i-ofr-convert');
      const { clickId } = await start(t);

      const first = await convert(clickId, 'open').expect(200);
      expect(first.body).toEqual(
        expect.objectContaining({ granted: true, offerCompleted: false }),
      );
      const again = await convert(clickId, 'open').expect(200);
      expect(again.body.granted).toBe(false);

      await convert(clickId, 'level-10', { secret: 'wrong' }).expect(401);
      await convert(clickId, 'level-10', {
        ts: Math.floor(Date.now() / 1000) - 3600,
      }).expect(401);
      await convert(clickId, 'no-such-step').expect(404);

      const pending = await request(http)
        .get('/v1/rewards/pending')
        .auth(t, { type: 'bearer' })
        .expect(200);
      expect(pending.body).toEqual([
        expect.objectContaining({
          id: first.body.grantId,
          rewardType: 'points',
          amount: 200,
          label: 'Bubble Bakery: Install and open the game',
        }),
      ]);

      const wall = await request(http)
        .get('/v1/offers')
        .auth(t, { type: 'bearer' })
        .expect(200);
      expect(wall.body.offers[0]).toEqual(
        expect.objectContaining({
          id: 'ofr_bubble-bakery',
          status: 'in_progress',
          earnedAmount: 200,
        }),
      );
      expect(wall.body.offers[0].steps[0].done).toBe(true);
    });

    it('started offers come first, and a finished offer makes room for the next', async () => {
      const t = await session('i-ofr-finish');
      const { clickId } = await start(t, 'ofr_sky-sprint');
      let wall = await request(http)
        .get('/v1/offers')
        .auth(t, { type: 'bearer' })
        .expect(200);
      expect(wall.body.offers[0].id).toBe('ofr_sky-sprint');

      for (const step of ['open', 'run-1000', 'world-3'])
        await convert(clickId, step, {
          secret: 'dev-conversion-secret-sky-sprint',
        }).expect(200);
      wall = await request(http)
        .get('/v1/offers')
        .auth(t, { type: 'bearer' })
        .expect(200);
      const ids = (wall.body.offers as Array<{ id: string }>).map((o) => o.id);
      expect(ids).not.toContain('ofr_sky-sprint');
      expect(ids).toEqual([
        'ofr_bubble-bakery',
        'ofr_galaxy-gardens',
        'ofr_puzzle-pond',
      ]);
    });

    it('the demo store page simulates the advertiser reporting progress', async () => {
      const t = await session('i-ofr-store');
      const { clickId } = await start(t, 'ofr_galaxy-gardens');
      const page = await request(http)
        .get(`/store/ofr_galaxy-gardens?click=${clickId}`)
        .expect(200)
        .expect('Content-Type', /html/);
      expect(page.text).toContain('Simulate: Grow your first planet');
      await request(http)
        .post('/store/ofr_galaxy-gardens/simulate')
        .type('form')
        .send({ click: clickId, step: 'first-planet' })
        .expect(303);
      const pending = await request(http)
        .get('/v1/rewards/pending')
        .auth(t, { type: 'bearer' })
        .expect(200);
      expect(
        (pending.body as Array<{ amount: number }>).map((g) => g.amount),
      ).toEqual([600]);
    });
  });

  describe('rewarded flow', () => {
    it('impression -> complete -> claim (idempotent) -> pending -> ack', async () => {
      const t = await session('i-rw');
      const ad = (
        await request(http)
          .get('/v1/ads?placement=rewarded')
          .auth(t, { type: 'bearer' })
          .expect(200)
      ).body;
      expect(ad.reward).toEqual(
        expect.objectContaining({
          type: expect.any(String),
          amount: expect.any(Number),
        }),
      );

      // cannot claim before the video completed
      await request(http)
        .post('/v1/rewards/claim')
        .auth(t, { type: 'bearer' })
        .send({ impressionId: ad.impressionId })
        .expect(409);

      const ev = (id: string, type: string) => ({
        eventId: `${ad.impressionId}-${id}`,
        type,
        impressionId: ad.impressionId,
      });
      const tracked = await request(http)
        .post('/v1/events')
        .auth(t, { type: 'bearer' })
        .send({
          events: [
            ev('1', 'impression'),
            ev('2', 'complete'),
            ev('2', 'complete'),
          ],
        })
        .expect(200);
      expect(tracked.body).toEqual({ accepted: 2, duplicates: 1, rejected: 0 });

      const claim1 = await request(http)
        .post('/v1/rewards/claim')
        .auth(t, { type: 'bearer' })
        .send({ impressionId: ad.impressionId })
        .expect(200);
      const claim2 = await request(http)
        .post('/v1/rewards/claim')
        .auth(t, { type: 'bearer' })
        .send({ impressionId: ad.impressionId })
        .expect(200);
      expect(claim2.body.id).toBe(claim1.body.id);
      expect(claim1.body.amount).toBe(ad.reward.amount);

      const pending = await request(http)
        .get('/v1/rewards/pending')
        .auth(t, { type: 'bearer' })
        .expect(200);
      expect((pending.body as Array<{ id: string }>).map((g) => g.id)).toEqual([
        claim1.body.id,
      ]);

      await request(http)
        .post('/v1/rewards/ack')
        .auth(t, { type: 'bearer' })
        .send({ grantIds: [claim1.body.id] })
        .expect(200, { acknowledged: 1 });
      await request(http)
        .get('/v1/rewards/pending')
        .auth(t, { type: 'bearer' })
        .expect(200, []);
    });

    it("one install cannot track or claim another install's impression", async () => {
      const owner = await session('i-owner');
      const thief = await session('i-thief');
      const ad = (
        await request(http)
          .get('/v1/ads?placement=rewarded')
          .auth(owner, { type: 'bearer' })
          .expect(200)
      ).body;
      const res = await request(http)
        .post('/v1/events')
        .auth(thief, { type: 'bearer' })
        .send({
          events: [
            { eventId: 'x-1', type: 'complete', impressionId: ad.impressionId },
          ],
        })
        .expect(200);
      expect(res.body.rejected).toBe(1);
      await request(http)
        .post('/v1/rewards/claim')
        .auth(thief, { type: 'bearer' })
        .send({ impressionId: ad.impressionId })
        .expect(404);
    });

    it('banner impressions are not claimable', async () => {
      const t = await session('i-banner-claim');
      const ad = (
        await request(http)
          .get('/v1/ads?placement=banner')
          .auth(t, { type: 'bearer' })
          .expect(200)
      ).body;
      await request(http)
        .post('/v1/rewards/claim')
        .auth(t, { type: 'bearer' })
        .send({ impressionId: ad.impressionId })
        .expect(404);
    });
  });

  describe('admin', () => {
    it('is protected by basic auth', () =>
      request(http).get('/admin').expect(401));
    it('reports stats', async () => {
      const res = await request(http)
        .get('/admin/api/stats')
        .auth('admin', 'admin')
        .expect(200);
      expect(res.body.campaigns).toHaveLength(6);
      expect(res.body.offers).toHaveLength(4);
      expect(
        (res.body.offers as Array<{ id: string; paidOut: number }>).find(
          (o) => o.id === 'ofr_galaxy-gardens',
        ).paidOut,
      ).toBe(600);
    });
  });
});
