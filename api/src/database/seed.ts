import { Injectable, Logger, OnApplicationBootstrap } from '@nestjs/common';
import { ConfigService } from '@nestjs/config';
import { InjectRepository } from '@nestjs/typeorm';
import { join } from 'path';
import { Repository } from 'typeorm';
import { generateCreatives } from '../creatives/designs';
import { App, Campaign, Creative } from './entities';

interface SeedCampaign {
  slug: string;
  advertiser: string;
  title: string;
  body: string;
  cta: string;
  weight: number;
  reward: { type: string; amount: number; label: string };
}

/** Fictional advertisers used for local development and demos. */
export const SEED_CAMPAIGNS: SeedCampaign[] = [
  {
    slug: 'crunchy-paws',
    advertiser: 'Crunchy Paws',
    title: 'Crunchy Paws Kibble',
    body: 'Real chicken, zero fillers. Tails will wag!',
    cta: 'Shop now',
    weight: 12,
    reward: { type: 'points', amount: 250, label: '+250 points' },
  },
  {
    slug: 'fetch-fun',
    advertiser: 'Fetch & Fun Toys',
    title: 'Fetch & Fun Toys',
    body: 'Squeaky balls, flying discs and endless zoomies.',
    cta: 'See toys',
    weight: 10,
    reward: { type: 'boost_2x', amount: 60, label: '2x points for 60 s' },
  },
  {
    slug: 'puzzle-pond',
    advertiser: 'Puzzle Pond Studio',
    title: 'Puzzle Pond',
    body: 'Slide, match and relax: 500 cosy levels.',
    cta: 'Play free',
    weight: 8,
    reward: {
      type: 'treat',
      amount: 40,
      label: 'A tasty treat (+40 affection)',
    },
  },
  {
    slug: 'tail-waggers',
    advertiser: 'Tail Waggers Bakery',
    title: 'Tail Waggers Treats',
    body: 'Bite-size bones baked with love.',
    cta: 'Get treats',
    weight: 10,
    reward: { type: 'treat', amount: 60, label: 'A big treat (+60 affection)' },
  },
  {
    slug: 'sky-sprint',
    advertiser: 'Moonlit Games',
    title: 'Sky Sprint',
    body: 'Dash across moonlit mountains. How far can you run?',
    cta: 'Install',
    weight: 6,
    reward: { type: 'points', amount: 400, label: '+400 points' },
  },
  {
    slug: 'cozy-kennel',
    advertiser: 'Cozy Kennel Co.',
    title: 'Cozy Kennel Beds',
    body: 'The comfiest nap spot in the house.',
    cta: 'Learn more',
    weight: 8,
    reward: { type: 'boost_2x', amount: 90, label: '2x points for 90 s' },
  },
];

export const DEMO_APP = {
  id: 'app_dogpark',
  key: 'app_dogpark_dev',
  name: 'Pawfect Park',
  postbackSecret: 'dev-postback-secret',
};

/** Creates the demo app, campaigns and creative images on first start. */
@Injectable()
export class SeedService implements OnApplicationBootstrap {
  private readonly logger = new Logger(SeedService.name);

  constructor(
    @InjectRepository(App) private readonly apps: Repository<App>,
    @InjectRepository(Campaign)
    private readonly campaigns: Repository<Campaign>,
    @InjectRepository(Creative)
    private readonly creatives: Repository<Creative>,
    private readonly config: ConfigService,
  ) {}

  async onApplicationBootstrap(): Promise<void> {
    const written = generateCreatives(
      join(process.cwd(), 'public', 'creatives'),
    );
    if (written.length)
      this.logger.log(`Generated ${written.length} creative images`);

    if ((await this.apps.count()) > 0) return;

    const base = this.config
      .get<string>('PUBLIC_BASE_URL', 'http://localhost:3000')
      .replace(/\/$/, '');
    await this.apps.save({
      ...DEMO_APP,
      postbackUrl: `${base}/dev/postback-sink`,
      enabled: true,
      minSdkVersion: '0.1.0',
    });

    for (const c of SEED_CAMPAIGNS) {
      await this.campaigns.save({
        id: `cmp_${c.slug}`,
        advertiser: c.advertiser,
        name: `${c.advertiser} demo`,
        active: true,
        weight: c.weight,
        frequencyCapPerHour: 4,
        clickUrl: `https://example.com/${c.slug}`,
        rewardType: c.reward.type,
        rewardAmount: c.reward.amount,
        rewardLabel: c.reward.label,
      });
      const common = {
        campaignId: `cmp_${c.slug}`,
        title: c.title,
        body: c.body,
        cta: c.cta,
      };
      await this.creatives.save([
        {
          ...common,
          id: `crv_${c.slug}_banner`,
          placement: 'banner',
          imagePath: `${c.slug}-icon.png`,
          durationSec: 0,
        },
        {
          ...common,
          id: `crv_${c.slug}_interstitial`,
          placement: 'interstitial',
          imagePath: `${c.slug}-hero.png`,
          durationSec: 4,
        },
        {
          ...common,
          id: `crv_${c.slug}_rewarded`,
          placement: 'rewarded',
          imagePath: `${c.slug}-hero.png`,
          durationSec: 8,
        },
      ]);
    }
    this.logger.log(
      `Seeded app '${DEMO_APP.key}' with ${SEED_CAMPAIGNS.length} campaigns`,
    );
  }
}
