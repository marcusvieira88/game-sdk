import {
  Body,
  Controller,
  Get,
  Headers,
  HttpCode,
  Injectable,
  Logger,
  Module,
  Post,
  Req,
} from '@nestjs/common';
import { ConfigService } from '@nestjs/config';
import { Interval } from '@nestjs/schedule';
import { ApiExcludeController } from '@nestjs/swagger';
import { InjectRepository, TypeOrmModule } from '@nestjs/typeorm';
import { Request } from 'express';
import { LessThanOrEqual, Repository } from 'typeorm';
import { addSeconds, signPayload, verifySignature } from '../common/util';
import { App, Grant, PostbackAttempt } from '../database/entities';

export const MAX_POSTBACK_ATTEMPTS = 6;

/** Body of the server-to-server reward postback sent to the game's backend. */
export interface RewardPostback {
  grantId: string;
  appId: string;
  installId: string;
  userId: string | null;
  impressionId: string;
  rewardType: string;
  amount: number;
  createdAt: string;
}

/**
 * Sends signed reward postbacks to the app's backend with retries.
 * Headers: X-Timestamp and X-Signature = sha256=HMAC(secret, `${timestamp}.${body}`).
 */
@Injectable()
export class PostbacksService {
  private readonly logger = new Logger(PostbacksService.name);
  private running = false;

  constructor(
    @InjectRepository(PostbackAttempt)
    private readonly attempts: Repository<PostbackAttempt>,
    @InjectRepository(Grant) private readonly grants: Repository<Grant>,
    @InjectRepository(App) private readonly apps: Repository<App>,
  ) {}

  async enqueue(grant: Grant): Promise<void> {
    const app = await this.apps.findOne({ where: { id: grant.appId } });
    if (!app?.postbackUrl) return;
    await this.attempts.save(
      this.attempts.create({
        grantId: grant.id,
        url: app.postbackUrl,
        nextAttemptAt: new Date(),
        status: 'pending',
      }),
    );
  }

  @Interval(3000)
  async processDue(): Promise<void> {
    if (this.running) return;
    this.running = true;
    try {
      const due = await this.attempts.find({
        where: {
          status: 'pending',
          nextAttemptAt: LessThanOrEqual(new Date()),
        },
        take: 20,
      });
      for (const a of due) await this.deliver(a);
    } finally {
      this.running = false;
    }
  }

  private async deliver(attempt: PostbackAttempt): Promise<void> {
    const grant = await this.grants.findOne({ where: { id: attempt.grantId } });
    const app = grant
      ? await this.apps.findOne({ where: { id: grant.appId } })
      : null;
    if (!grant || !app) {
      await this.attempts.update(attempt.id, {
        status: 'failed',
        lastError: 'grant or app missing',
      });
      return;
    }
    const payload: RewardPostback = {
      grantId: grant.id,
      appId: grant.appId,
      installId: grant.installId,
      userId: grant.userId,
      impressionId: grant.impressionId,
      rewardType: grant.rewardType,
      amount: grant.amount,
      createdAt: grant.createdAt.toISOString(),
    };
    const body = JSON.stringify(payload);
    const timestamp = Math.floor(Date.now() / 1000).toString();
    const n = attempt.attempts + 1;
    try {
      const res = await fetch(attempt.url, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'X-Timestamp': timestamp,
          'X-Signature': signPayload(app.postbackSecret, timestamp, body),
        },
        body,
        signal: AbortSignal.timeout(5000),
      });
      if (res.ok) {
        await this.attempts.update(attempt.id, {
          status: 'delivered',
          attempts: n,
          responseStatus: res.status,
          lastError: null,
        });
        return;
      }
      await this.retryLater(attempt, n, res.status, `HTTP ${res.status}`);
    } catch (e) {
      await this.retryLater(attempt, n, null, (e as Error).message);
    }
  }

  private async retryLater(
    attempt: PostbackAttempt,
    n: number,
    status: number | null,
    error: string,
  ): Promise<void> {
    const failed = n >= MAX_POSTBACK_ATTEMPTS;
    // exponential backoff: 5s, 10s, 20s, 40s, 80s
    await this.attempts.update(attempt.id, {
      attempts: n,
      responseStatus: status,
      lastError: error,
      status: failed ? 'failed' : 'pending',
      nextAttemptAt: addSeconds(new Date(), 5 * 2 ** (n - 1)),
    });
    this.logger.warn(
      `Postback for ${attempt.grantId} attempt ${n} failed: ${error}${failed ? ' (giving up)' : ''}`,
    );
  }
}

/**
 * Local stand-in for a game backend, so postbacks can be watched without one.
 * Disabled when NODE_ENV=production.
 */
@ApiExcludeController()
@Controller('dev/postback-sink')
export class PostbackSinkController {
  private readonly logger = new Logger('PostbackSink');
  private readonly received: Array<{
    at: string;
    valid: boolean;
    payload: unknown;
  }> = [];

  constructor(
    private readonly config: ConfigService,
    @InjectRepository(App) private readonly apps: Repository<App>,
  ) {}

  @Post()
  @HttpCode(200)
  async receive(
    @Req() req: Request & { rawBody?: Buffer },
    @Body() payload: RewardPostback,
    @Headers('x-timestamp') ts: string,
    @Headers('x-signature') sig: string,
  ): Promise<{ ok: boolean }> {
    if (this.config.get('NODE_ENV') === 'production') return { ok: false };
    const app = await this.apps.findOne({ where: { id: payload.appId } });
    const raw = req.rawBody?.toString('utf8') ?? JSON.stringify(payload);
    const valid = !!app && verifySignature(app.postbackSecret, ts, raw, sig);
    this.received.unshift({ at: new Date().toISOString(), valid, payload });
    this.received.length = Math.min(this.received.length, 50);
    this.logger.log(
      `Reward postback ${payload.grantId} (${payload.rewardType} x${payload.amount}) signature ${valid ? 'OK' : 'INVALID'}`,
    );
    return { ok: valid };
  }

  @Get()
  list() {
    return this.received;
  }
}

@Module({
  imports: [TypeOrmModule.forFeature([PostbackAttempt, Grant, App])],
  controllers: [PostbackSinkController],
  providers: [PostbacksService],
  exports: [PostbacksService],
})
export class PostbacksModule {}
