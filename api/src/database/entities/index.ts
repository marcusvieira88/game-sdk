import {
  Column,
  CreateDateColumn,
  Entity,
  Index,
  ManyToOne,
  OneToMany,
  PrimaryColumn,
  PrimaryGeneratedColumn,
  JoinColumn,
} from 'typeorm';

export type Placement = 'banner' | 'interstitial' | 'rewarded';
export const PLACEMENTS: Placement[] = ['banner', 'interstitial', 'rewarded'];

/** A game that integrates the SDK. */
@Entity('apps')
export class App {
  @PrimaryColumn('text') id!: string;
  /** Public key the SDK sends on init (X-App-Key). */
  @Index({ unique: true }) @Column('text') key!: string;
  @Column('text') name!: string;
  /** Shared secret used to sign server-to-server reward postbacks. */
  @Column('text') postbackSecret!: string;
  @Column('text', { nullable: true }) postbackUrl!: string | null;
  /** Kill switch: when false the SDK initialises but shows no ads. */
  @Column('boolean', { default: true }) enabled!: boolean;
  @Column('text', { default: '0.1.0' }) minSdkVersion!: string;
  @CreateDateColumn() createdAt!: Date;
}

/** An advertiser's campaign; owns one creative per placement. */
@Entity('campaigns')
export class Campaign {
  @PrimaryColumn('text') id!: string;
  @Column('text') advertiser!: string;
  @Column('text') name!: string;
  @Column('boolean', { default: true }) active!: boolean;
  /** Relative chance of being picked among eligible campaigns. */
  @Column('integer', { default: 10 }) weight!: number;
  /** Max impressions of this campaign per install, per format, per hour. */
  @Column('integer', { default: 3 }) frequencyCapPerHour!: number;
  @Column('text') clickUrl!: string;
  @Column('text', { nullable: true }) rewardType!: string | null;
  @Column('integer', { nullable: true }) rewardAmount!: number | null;
  @Column('text', { nullable: true }) rewardLabel!: string | null;
  @OneToMany(() => Creative, (c) => c.campaign) creatives!: Creative[];
}

@Entity('creatives')
export class Creative {
  @PrimaryColumn('text') id!: string;
  @ManyToOne(() => Campaign, (c) => c.creatives, { eager: true })
  @JoinColumn({ name: 'campaignId' })
  campaign!: Campaign;
  @Column('text') campaignId!: string;
  @Column('text') placement!: Placement;
  /** Path under /creatives (served statically). */
  @Column('text') imagePath!: string;
  @Column('text') title!: string;
  @Column('text') body!: string;
  @Column('text') cta!: string;
  /** Rewarded: seconds to watch before the reward. Interstitial: seconds before it can be closed. */
  @Column('integer', { default: 0 }) durationSec!: number;
}

/** One SDK installation (random id generated on the device). */
@Entity('installs')
export class Install {
  @PrimaryColumn('text') id!: string;
  @Column('text') appId!: string;
  @Column('text', { nullable: true }) userId!: string | null;
  @Column('text') platform!: string;
  @Column('text') sdkVersion!: string;
  @Column('boolean', { default: false }) consent!: boolean;
  @CreateDateColumn() firstSeenAt!: Date;
  @Column('datetime') lastSeenAt!: Date;
}

/** An ad that was served to an install, with its lifecycle timestamps. */
@Entity('impressions')
@Index(['installId', 'campaignId', 'servedAt'])
export class Impression {
  @PrimaryColumn('text') id!: string;
  @Column('text') appId!: string;
  @Column('text') installId!: string;
  @Column('text') campaignId!: string;
  @Column('text') creativeId!: string;
  @Column('text') placement!: Placement;
  @Column('datetime') servedAt!: Date;
  @Column('datetime') expiresAt!: Date;
  @Column('datetime', { nullable: true }) impressedAt!: Date | null;
  @Column('datetime', { nullable: true }) viewableAt!: Date | null;
  @Column('datetime', { nullable: true }) clickedAt!: Date | null;
  @Column('datetime', { nullable: true }) completedAt!: Date | null;
  @Column('datetime', { nullable: true }) closedAt!: Date | null;
}

/** Raw tracking event; eventId makes client retries idempotent. */
@Entity('events')
export class EventRecord {
  @PrimaryColumn('text') eventId!: string;
  @Column('text') installId!: string;
  @Column('text', { nullable: true }) impressionId!: string | null;
  @Column('text') type!: string;
  @Column('text', { nullable: true }) name!: string | null;
  @Column('simple-json', { nullable: true }) props!: Record<
    string,
    unknown
  > | null;
  @Column('datetime', { nullable: true }) clientTs!: Date | null;
  @CreateDateColumn() receivedAt!: Date;
}

export type GrantStatus = 'pending' | 'acknowledged';

/** A reward the game must credit. The server's record is authoritative. */
@Entity('grants')
export class Grant {
  @PrimaryColumn('text') id!: string;
  @Column('text') appId!: string;
  @Column('text') installId!: string;
  @Column('text', { nullable: true }) userId!: string | null;
  /** What earned it: a rewarded impression id, or `<offerProgressId>:<stepId>` for an offer step. */
  @Index({ unique: true }) @Column('text') impressionId!: string;
  @Column('text') rewardType!: string;
  @Column('integer') amount!: number;
  @Column('text', { nullable: true }) label!: string | null;
  @Column('text', { default: 'pending' }) status!: GrantStatus;
  @CreateDateColumn() createdAt!: Date;
  @Column('datetime', { nullable: true }) acknowledgedAt!: Date | null;
}

export type PostbackStatus = 'pending' | 'delivered' | 'failed';

/** Delivery state of a server-to-server reward postback. */
@Entity('postback_attempts')
export class PostbackAttempt {
  @PrimaryGeneratedColumn() id!: number;
  @Index() @Column('text') grantId!: string;
  @Column('text') url!: string;
  @Column('integer', { default: 0 }) attempts!: number;
  @Column('text', { default: 'pending' }) status!: PostbackStatus;
  @Column('datetime') nextAttemptAt!: Date;
  @Column('integer', { nullable: true }) responseStatus!: number | null;
  @Column('text', { nullable: true }) lastError!: string | null;
  @CreateDateColumn() createdAt!: Date;
}

/** One goal inside an offer, e.g. "Reach level 10", with its own reward. */
export interface OfferStep {
  id: string;
  title: string;
  amount: number;
}

/**
 * A "play another game and earn rewards" offer shown on the full-page offer wall.
 * The advertiser's game reports progress with signed conversion postbacks.
 */
@Entity('offers')
export class Offer {
  @PrimaryColumn('text') id!: string;
  @Column('text') advertiser!: string;
  /** Name of the advertised game. */
  @Column('text') game!: string;
  @Column('text') tagline!: string;
  /** Artwork slug: `<art>-icon.png` and `<art>-hero.png` under /creatives. */
  @Column('text') art!: string;
  @Column('text') accentColor!: string;
  @Column('text') rewardType!: string;
  @Column('simple-json') steps!: OfferStep[];
  @Column('boolean', { default: true }) active!: boolean;
  /** Higher first when choosing which offers to show. */
  @Column('integer', { default: 10 }) weight!: number;
  /** Shared with the advertiser to sign conversion postbacks. */
  @Column('text') conversionSecret!: string;
}

/** An install that started an offer, and the steps it has completed so far. */
@Entity('offer_progress')
@Index(['installId', 'offerId'], { unique: true })
export class OfferProgress {
  /** Also the click id handed to the advertiser. */
  @PrimaryColumn('text') id!: string;
  @Column('text') appId!: string;
  @Column('text') installId!: string;
  @Column('text', { nullable: true }) userId!: string | null;
  @Column('text') offerId!: string;
  @Column('simple-json') completedSteps!: string[];
  @Column('datetime') startedAt!: Date;
  @Column('datetime', { nullable: true }) completedAt!: Date | null;
}

export const ENTITIES = [
  App,
  Campaign,
  Creative,
  Install,
  Impression,
  EventRecord,
  Grant,
  PostbackAttempt,
  Offer,
  OfferProgress,
];
