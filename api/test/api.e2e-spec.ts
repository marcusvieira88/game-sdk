import { NestExpressApplication } from '@nestjs/platform-express';
import { Test } from '@nestjs/testing';
import request from 'supertest';
import { App as Server } from 'supertest/types';

process.env.DB_PATH = ':memory:';
process.env.JWT_SECRET = 'test-secret';

import { AppModule } from '../src/app.module';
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
    });
  });
});
