import {
  Body,
  Controller,
  Get,
  Header,
  Headers,
  HttpCode,
  Injectable,
  Module,
  NotFoundException,
  Param,
  Post,
  Query,
  Req,
  Res,
  UnauthorizedException,
  UseGuards,
} from '@nestjs/common';
import { ConfigService } from '@nestjs/config';
import {
  ApiBearerAuth,
  ApiExcludeController,
  ApiHeader,
  ApiOperation,
  ApiTags,
} from '@nestjs/swagger';
import { InjectRepository, TypeOrmModule } from '@nestjs/typeorm';
import { IsString, MaxLength } from 'class-validator';
import type { Request, Response } from 'express';
import { Repository } from 'typeorm';
import { Session, SessionGuard } from '../auth/auth';
import type { SessionClaims } from '../auth/auth';
import { newId, verifySignature } from '../common/util';
import { Grant, Offer, OfferProgress } from '../database/entities';
import {
  PostbacksModule,
  PostbacksService,
} from '../postbacks/postbacks.module';

/** How many offers the full-page offer wall shows at once. */
export const OFFERS_PER_PAGE = 3;
/** Conversion postbacks older than this are rejected (replay protection). */
export const CONVERSION_MAX_AGE_SEC = 300;

export interface OfferStepDto {
  id: string;
  title: string;
  amount: number;
  done: boolean;
}

export interface OfferDto {
  id: string;
  advertiser: string;
  game: string;
  tagline: string;
  iconUrl: string;
  heroUrl: string;
  accentColor: string;
  rewardType: string;
  rewardUnit: string;
  totalAmount: number;
  earnedAmount: number;
  status: 'new' | 'in_progress';
  steps: OfferStepDto[];
}

export interface OfferWallDto {
  title: string;
  subtitle: string;
  offers: OfferDto[];
}

export interface StartOfferResponse {
  clickId: string;
  clickUrl: string;
}

export class ConversionDto {
  /** The click id the advertiser received in the store URL. */
  @IsString() @MaxLength(64) clickId!: string;
  @IsString() @MaxLength(64) stepId!: string;
}

export interface ConversionResult {
  granted: boolean;
  grantId: string | null;
  completedSteps: string[];
  offerCompleted: boolean;
}

const UNIT: Record<string, string> = { points: 'points' };

@Injectable()
export class OffersService {
  constructor(
    @InjectRepository(Offer) private readonly offers: Repository<Offer>,
    @InjectRepository(OfferProgress)
    private readonly progress: Repository<OfferProgress>,
    @InjectRepository(Grant) private readonly grants: Repository<Grant>,
    private readonly postbacks: PostbacksService,
    private readonly config: ConfigService,
  ) {}

  private base(): string {
    return this.config
      .get<string>('PUBLIC_BASE_URL', 'http://localhost:3000')
      .replace(/\/$/, '');
  }

  /**
   * The offers for this install: the ones it already started first, then new ones by weight.
   * Fully completed offers make room for the next one.
   */
  async wall(session: SessionClaims): Promise<OfferWallDto> {
    const all = await this.offers.find({ where: { active: true } });
    const mine = await this.progress.find({
      where: { installId: session.sub },
    });
    const byOffer = new Map(mine.map((p) => [p.offerId, p]));

    const open = all.filter((o) => !byOffer.get(o.id)?.completedAt);
    open.sort((a, b) => {
      const sa = byOffer.has(a.id) ? 1 : 0,
        sb = byOffer.has(b.id) ? 1 : 0;
      return sb - sa || b.weight - a.weight || a.id.localeCompare(b.id);
    });

    const base = this.base();
    return {
      title: 'Play games, earn rewards',
      subtitle:
        'Try a new game and reach the goals below. Every goal you reach pays out here.',
      offers: open.slice(0, OFFERS_PER_PAGE).map((o) => {
        const p = byOffer.get(o.id);
        const done = new Set(p?.completedSteps ?? []);
        return {
          id: o.id,
          advertiser: o.advertiser,
          game: o.game,
          tagline: o.tagline,
          iconUrl: `${base}/creatives/${o.art}-icon.png`,
          heroUrl: `${base}/creatives/${o.art}-hero.png`,
          accentColor: o.accentColor,
          rewardType: o.rewardType,
          rewardUnit: UNIT[o.rewardType] ?? o.rewardType,
          totalAmount: o.steps.reduce((sum, s) => sum + s.amount, 0),
          earnedAmount: o.steps
            .filter((s) => done.has(s.id))
            .reduce((sum, s) => sum + s.amount, 0),
          status: p ? 'in_progress' : 'new',
          steps: o.steps.map((s) => ({ ...s, done: done.has(s.id) })),
        };
      }),
    };
  }

  /** Records that the player tapped "Play" (idempotent) and returns the tracked store link. */
  async start(
    session: SessionClaims,
    offerId: string,
  ): Promise<StartOfferResponse> {
    const offer = await this.offers.findOne({
      where: { id: offerId, active: true },
    });
    if (!offer) throw new NotFoundException('Unknown offer');
    let p = await this.progress.findOne({
      where: { installId: session.sub, offerId },
    });
    if (!p) {
      p = await this.progress.save(
        this.progress.create({
          id: newId('clk'),
          appId: session.appId,
          installId: session.sub,
          userId: session.userId ?? null,
          offerId,
          completedSteps: [],
          startedAt: new Date(),
          completedAt: null,
        }),
      );
    }
    return {
      clickId: p.id,
      clickUrl: `${this.base()}/store/${offer.id}?click=${p.id}`,
    };
  }

  /**
   * The advertiser reports that the player reached a step. Grants that step's reward once
   * (repeat reports are no-ops) through the same grant pipeline as rewarded ads.
   */
  async convert(clickId: string, stepId: string): Promise<ConversionResult> {
    const p = await this.progress.findOne({ where: { id: clickId } });
    if (!p) throw new NotFoundException('Unknown click id');
    const offer = await this.offers.findOne({ where: { id: p.offerId } });
    const step = offer?.steps.find((s) => s.id === stepId);
    if (!offer || !step) throw new NotFoundException('Unknown step');

    const result = (granted: boolean, grantId: string | null) => ({
      granted,
      grantId,
      completedSteps: p.completedSteps,
      offerCompleted: !!p.completedAt,
    });
    if (p.completedSteps.includes(stepId)) return result(false, null);
    // A grant already written by an earlier, half-finished attempt is reused, never duplicated.
    const existing = await this.grants.findOne({
      where: { impressionId: `${p.id}:${step.id}` },
    });

    const grant =
      existing ??
      (await this.grants.save(
        this.grants.create({
          id: newId('grt'),
          appId: p.appId,
          installId: p.installId,
          userId: p.userId,
          impressionId: `${p.id}:${step.id}`,
          rewardType: offer.rewardType,
          amount: step.amount,
          label: `${offer.game}: ${step.title}`,
          status: 'pending',
          acknowledgedAt: null,
        }),
      ));
    p.completedSteps = [...p.completedSteps, stepId];
    if (offer.steps.every((s) => p.completedSteps.includes(s.id)))
      p.completedAt = new Date();
    await this.progress.save(p);
    if (!existing) await this.postbacks.enqueue(grant);
    return result(true, grant.id);
  }

  /** Checks the advertiser's HMAC signature, then converts. */
  async convertSigned(
    dto: ConversionDto,
    raw: string,
    timestamp: string,
    signature: string,
  ): Promise<ConversionResult> {
    const p = await this.progress.findOne({ where: { id: dto.clickId } });
    const offer = p
      ? await this.offers.findOne({ where: { id: p.offerId } })
      : null;
    const age = Math.abs(Date.now() / 1000 - Number(timestamp));
    if (
      !offer ||
      !Number.isFinite(age) ||
      age > CONVERSION_MAX_AGE_SEC ||
      !verifySignature(offer.conversionSecret, timestamp, raw, signature)
    )
      throw new UnauthorizedException('Invalid conversion signature');
    return this.convert(dto.clickId, dto.stepId);
  }

  async storePage(offerId: string, clickId: string) {
    const offer = await this.offers.findOne({ where: { id: offerId } });
    if (!offer) throw new NotFoundException('Unknown offer');
    const p = clickId
      ? await this.progress.findOne({ where: { id: clickId, offerId } })
      : null;
    return { offer, progress: p };
  }
}

@ApiTags('sdk')
@ApiBearerAuth()
@UseGuards(SessionGuard)
@Controller('v1/offers')
export class OffersController {
  constructor(private readonly service: OffersService) {}

  @Get()
  @ApiOperation({
    summary: 'Offers for the full-page offer wall (up to 3, started first)',
  })
  wall(@Session() s: SessionClaims): Promise<OfferWallDto> {
    return this.service.wall(s);
  }

  @Post(':id/start')
  @HttpCode(200)
  @ApiOperation({
    summary: 'The player tapped Play: record the click, return the store link',
  })
  start(
    @Session() s: SessionClaims,
    @Param('id') id: string,
  ): Promise<StartOfferResponse> {
    return this.service.start(s, id);
  }
}

/** Server-to-server: the advertiser's backend reports progress. */
@ApiTags('advertisers')
@Controller('v1/offers/conversions')
export class ConversionsController {
  constructor(private readonly service: OffersService) {}

  @Post()
  @HttpCode(200)
  @ApiOperation({
    summary:
      'Advertiser reports that a player reached a step (signed, idempotent)',
  })
  @ApiHeader({ name: 'X-Timestamp', required: true })
  @ApiHeader({
    name: 'X-Signature',
    required: true,
    description: 'sha256=HMAC(conversionSecret, `${timestamp}.${body}`)',
  })
  convert(
    @Req() req: Request & { rawBody?: Buffer },
    @Body() dto: ConversionDto,
    @Headers('x-timestamp') ts: string,
    @Headers('x-signature') sig: string,
  ): Promise<ConversionResult> {
    const raw = req.rawBody?.toString('utf8') ?? JSON.stringify(dto);
    return this.service.convertSigned(dto, raw, ts, sig);
  }
}

/**
 * A pretend app-store page for the fictional games, so the whole offer loop can be tried
 * locally: the "simulate" buttons play the part of the advertiser's game reporting progress.
 * Disabled when NODE_ENV=production.
 */
@ApiExcludeController()
@Controller('store')
export class MockStoreController {
  constructor(
    private readonly service: OffersService,
    private readonly config: ConfigService,
  ) {}

  private guard() {
    if (this.config.get('NODE_ENV') === 'production')
      throw new NotFoundException();
  }

  @Get(':offerId')
  @Header('Content-Type', 'text/html; charset=utf-8')
  async page(
    @Param('offerId') offerId: string,
    @Query('click') click = '',
    @Query('done') done = '',
  ): Promise<string> {
    this.guard();
    const { offer, progress } = await this.service.storePage(offerId, click);
    return renderStore(offer, progress, click, done);
  }

  @Post(':offerId/simulate')
  async simulate(
    @Param('offerId') offerId: string,
    @Body() body: { click?: string; step?: string },
    @Res() res: Response,
  ): Promise<void> {
    this.guard();
    const click = String(body.click ?? '');
    const step = String(body.step ?? '');
    await this.service.convert(click, step);
    res.redirect(
      303,
      `/store/${encodeURIComponent(offerId)}?click=${encodeURIComponent(click)}&done=${encodeURIComponent(step)}`,
    );
  }
}

const esc = (v: string | number | null | undefined) =>
  String(v ?? '').replace(
    /[&<>"']/g,
    (ch) =>
      ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[
        ch
      ]!,
  );

function renderStore(
  offer: Offer,
  progress: OfferProgress | null,
  click: string,
  justDone: string,
): string {
  const done = new Set(progress?.completedSteps ?? []);
  const total = offer.steps.reduce((s, x) => s + x.amount, 0);
  const steps = offer.steps
    .map((s) => {
      const isDone = done.has(s.id);
      const action = !progress
        ? '<span class="muted">Open this page from the game to track progress</span>'
        : isDone
          ? '<span class="done">Reward sent ✓</span>'
          : `<form method="post" action="/store/${esc(offer.id)}/simulate">
               <input type="hidden" name="click" value="${esc(click)}">
               <input type="hidden" name="step" value="${esc(s.id)}">
               <button>Simulate: ${esc(s.title)}</button>
             </form>`;
      return `<li class="${isDone ? 'is-done' : ''}"><div><b>${esc(s.title)}</b><span class="amt">+${s.amount.toLocaleString('en-US')} ${esc(offer.rewardType)}</span></div>${action}</li>`;
    })
    .join('');
  const notice = justDone
    ? `<p class="notice">Progress reported. Switch back to the game: the reward arrives within a few seconds.</p>`
    : '';
  return `<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>${esc(offer.game)} (demo store)</title>
<style>
 body{margin:0;font-family:-apple-system,system-ui,sans-serif;background:#f4f5f8;color:#1c1f29}
 .hero{height:360px;background:url(/creatives/${esc(offer.art)}-hero.png) center top/auto 100% no-repeat,linear-gradient(#fff9,#fff9),url(/creatives/${esc(offer.art)}-hero.png) center/cover}
 main{max-width:760px;margin:-70px auto 40px;background:#fff;border-radius:20px;padding:28px;box-shadow:0 10px 30px #0002;position:relative}
 .head{display:flex;gap:20px;align-items:center}
 .head img{width:110px;height:110px;border-radius:24px;box-shadow:0 4px 12px #0003}
 h1{margin:0;font-size:30px} .by{color:#666;margin-top:4px}
 .pill{display:inline-block;margin-top:10px;background:${esc(offer.accentColor)};color:#fff;border-radius:999px;padding:6px 14px;font-weight:700}
 .demo{background:#fff6d6;border:1px solid #f0d97a;border-radius:12px;padding:12px 16px;margin:22px 0;font-size:14px}
 ul{list-style:none;padding:0;margin:0} li{display:flex;justify-content:space-between;align-items:center;gap:16px;padding:14px 0;border-top:1px solid #eee}
 li div{display:flex;flex-direction:column} .amt{color:#1f9e5c;font-weight:700;margin-top:4px}
 li.is-done b{text-decoration:line-through;color:#999}
 button{background:${esc(offer.accentColor)};color:#fff;border:0;border-radius:10px;padding:10px 14px;font-weight:700;cursor:pointer}
 .done{color:#1f9e5c;font-weight:700} .muted{color:#999;font-size:14px}
 .notice{background:#e7f8ef;border-radius:10px;padding:10px 14px;color:#176c43}
</style></head><body>
<div class="hero"></div>
<main>
 <div class="head"><img src="/creatives/${esc(offer.art)}-icon.png" alt="">
  <div><h1>${esc(offer.game)}</h1><div class="by">${esc(offer.advertiser)} · Free</div>
  <span class="pill">Earn up to ${total.toLocaleString('en-US')} ${esc(offer.rewardType)}</span></div></div>
 <p>${esc(offer.tagline)}</p>
 <div class="demo"><b>Demo store page.</b> ${esc(offer.game)} is a fictional game. In a real integration this link opens the app store, and the advertiser's own servers report each goal to <code>POST /v1/offers/conversions</code>. Here, the buttons below play that part.</div>
 ${notice}
 <ul>${steps}</ul>
</main></body></html>`;
}

@Module({
  imports: [
    TypeOrmModule.forFeature([Offer, OfferProgress, Grant]),
    PostbacksModule,
  ],
  controllers: [OffersController, ConversionsController, MockStoreController],
  providers: [OffersService],
  exports: [OffersService],
})
export class OffersModule {}
