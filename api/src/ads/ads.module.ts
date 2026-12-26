import {
  Controller,
  Get,
  Injectable,
  Module,
  Query,
  Res,
  UseGuards,
} from '@nestjs/common';
import { ConfigService } from '@nestjs/config';
import { ApiBearerAuth, ApiOperation, ApiTags } from '@nestjs/swagger';
import { InjectRepository, TypeOrmModule } from '@nestjs/typeorm';
import { IsIn } from 'class-validator';
import type { Response } from 'express';
import { MoreThan, Repository } from 'typeorm';
import { Session, SessionGuard } from '../auth/auth';
import type { SessionClaims } from '../auth/auth';
import { addSeconds, newId, pickWeighted } from '../common/util';
import { App, Creative, Impression, PLACEMENTS } from '../database/entities';
import type { Placement } from '../database/entities';

export class AdRequestQuery {
  @IsIn(PLACEMENTS) placement!: Placement;
}

export interface AdReward {
  type: string;
  amount: number;
  label: string;
}

export interface AdResponse {
  impressionId: string;
  adId: string;
  campaignId: string;
  placement: Placement;
  advertiser: string;
  title: string;
  body: string;
  cta: string;
  imageUrl: string;
  clickUrl: string;
  durationSec: number;
  reward: AdReward | null;
  expiresAt: string;
}

/** How long a served ad stays valid for tracking and reward claims. */
export const IMPRESSION_TTL_SEC = 30 * 60;

@Injectable()
export class AdsService {
  constructor(
    @InjectRepository(Creative)
    private readonly creatives: Repository<Creative>,
    @InjectRepository(Impression)
    private readonly impressions: Repository<Impression>,
    @InjectRepository(App) private readonly apps: Repository<App>,
    private readonly config: ConfigService,
  ) {}

  /** Picks an eligible creative (active campaign, under its hourly cap for this format) and records the impression. */
  async serve(
    session: SessionClaims,
    placement: Placement,
    rand = Math.random(),
  ): Promise<AdResponse | null> {
    const app = await this.apps.findOne({ where: { id: session.appId } });
    if (!app?.enabled) return null;

    const candidates = (
      await this.creatives.find({ where: { placement } })
    ).filter((c) => c.campaign.active);
    const hourAgo = addSeconds(new Date(), -3600);
    const eligible: Creative[] = [];
    for (const c of candidates) {
      const recent = await this.impressions.count({
        where: {
          installId: session.sub,
          campaignId: c.campaignId,
          // Capped per format: rotating banners must not use up the rewarded ads the player asks for.
          placement,
          servedAt: MoreThan(hourAgo),
        },
      });
      if (recent < c.campaign.frequencyCapPerHour) eligible.push(c);
    }

    const creative = pickWeighted(eligible, (c) => c.campaign.weight, rand);
    if (!creative) return null;

    const now = new Date();
    const impression = await this.impressions.save(
      this.impressions.create({
        id: newId('imp'),
        appId: session.appId,
        installId: session.sub,
        campaignId: creative.campaignId,
        creativeId: creative.id,
        placement,
        servedAt: now,
        expiresAt: addSeconds(now, IMPRESSION_TTL_SEC),
        impressedAt: null,
        viewableAt: null,
        clickedAt: null,
        completedAt: null,
        closedAt: null,
      }),
    );

    const base = this.config
      .get<string>('PUBLIC_BASE_URL', 'http://localhost:3000')
      .replace(/\/$/, '');
    const camp = creative.campaign;
    return {
      impressionId: impression.id,
      adId: creative.id,
      campaignId: camp.id,
      placement,
      advertiser: camp.advertiser,
      title: creative.title,
      body: creative.body,
      cta: creative.cta,
      imageUrl: `${base}/creatives/${creative.imagePath}`,
      clickUrl: camp.clickUrl,
      durationSec: creative.durationSec,
      reward:
        placement === 'rewarded' && camp.rewardType
          ? {
              type: camp.rewardType,
              amount: camp.rewardAmount ?? 0,
              label: camp.rewardLabel ?? '',
            }
          : null,
      expiresAt: impression.expiresAt.toISOString(),
    };
  }
}

@ApiTags('sdk')
@ApiBearerAuth()
@UseGuards(SessionGuard)
@Controller('v1/ads')
export class AdsController {
  constructor(private readonly ads: AdsService) {}

  @Get()
  @ApiOperation({ summary: 'Request an ad for a placement. 204 = no fill.' })
  async get(
    @Session() session: SessionClaims,
    @Query() query: AdRequestQuery,
    @Res({ passthrough: true }) res: Response,
  ): Promise<AdResponse | undefined> {
    const ad = await this.ads.serve(session, query.placement);
    if (!ad) {
      res.status(204);
      return undefined;
    }
    return ad;
  }
}

@Module({
  imports: [TypeOrmModule.forFeature([Creative, Impression, App])],
  controllers: [AdsController],
  providers: [AdsService],
  exports: [AdsService],
})
export class AdsModule {}
