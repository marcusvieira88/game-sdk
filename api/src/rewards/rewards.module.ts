import {
  Body,
  ConflictException,
  Controller,
  Get,
  HttpCode,
  Injectable,
  Module,
  NotFoundException,
  Post,
  UseGuards,
} from '@nestjs/common';
import { ApiBearerAuth, ApiOperation, ApiTags } from '@nestjs/swagger';
import { InjectRepository, TypeOrmModule } from '@nestjs/typeorm';
import { ArrayMaxSize, IsArray, IsString } from 'class-validator';
import { In, Repository } from 'typeorm';
import { Session, SessionGuard } from '../auth/auth';
import type { SessionClaims } from '../auth/auth';
import { newId } from '../common/util';
import { Campaign, Grant, Impression } from '../database/entities';
import {
  PostbacksModule,
  PostbacksService,
} from '../postbacks/postbacks.module';

export class ClaimRewardDto {
  @IsString() impressionId!: string;
}

export class AckRewardsDto {
  @IsArray() @ArrayMaxSize(100) @IsString({ each: true }) grantIds!: string[];
}

export interface GrantDto {
  id: string;
  impressionId: string;
  rewardType: string;
  amount: number;
  label: string | null;
  createdAt: string;
}

const toDto = (g: Grant): GrantDto => ({
  id: g.id,
  impressionId: g.impressionId,
  rewardType: g.rewardType,
  amount: g.amount,
  label: g.label,
  createdAt: g.createdAt.toISOString(),
});

@Injectable()
export class RewardsService {
  constructor(
    @InjectRepository(Grant) private readonly grants: Repository<Grant>,
    @InjectRepository(Impression)
    private readonly impressions: Repository<Impression>,
    @InjectRepository(Campaign)
    private readonly campaigns: Repository<Campaign>,
    private readonly postbacks: PostbacksService,
  ) {}

  /**
   * Creates the grant for a completed rewarded impression. Idempotent: claiming the same
   * impression again returns the existing grant.
   */
  async claim(session: SessionClaims, impressionId: string): Promise<GrantDto> {
    const imp = await this.impressions.findOne({
      where: { id: impressionId, installId: session.sub },
    });
    if (!imp || imp.placement !== 'rewarded')
      throw new NotFoundException('Unknown rewarded impression');

    const existing = await this.grants.findOne({ where: { impressionId } });
    if (existing) return toDto(existing);

    if (!imp.completedAt)
      throw new ConflictException('Ad was not watched to completion');
    if (imp.expiresAt.getTime() < Date.now())
      throw new ConflictException('Impression expired');

    const campaign = await this.campaigns.findOne({
      where: { id: imp.campaignId },
    });
    if (!campaign?.rewardType)
      throw new ConflictException('Campaign has no reward');

    const grant = await this.grants.save(
      this.grants.create({
        id: newId('grt'),
        appId: session.appId,
        installId: session.sub,
        userId: session.userId ?? null,
        impressionId,
        rewardType: campaign.rewardType,
        amount: campaign.rewardAmount ?? 0,
        label: campaign.rewardLabel,
        status: 'pending',
        acknowledgedAt: null,
      }),
    );
    await this.postbacks.enqueue(grant);
    return toDto(grant);
  }

  async pending(session: SessionClaims): Promise<GrantDto[]> {
    const list = await this.grants.find({
      where: { installId: session.sub, status: 'pending' },
      order: { createdAt: 'ASC' },
      take: 50,
    });
    return list.map(toDto);
  }

  async acknowledge(
    session: SessionClaims,
    grantIds: string[],
  ): Promise<{ acknowledged: number }> {
    if (grantIds.length === 0) return { acknowledged: 0 };
    const res = await this.grants.update(
      { id: In(grantIds), installId: session.sub, status: 'pending' },
      { status: 'acknowledged', acknowledgedAt: new Date() },
    );
    return { acknowledged: res.affected ?? 0 };
  }
}

@ApiTags('sdk')
@ApiBearerAuth()
@UseGuards(SessionGuard)
@Controller('v1/rewards')
export class RewardsController {
  constructor(private readonly service: RewardsService) {}

  @Post('claim')
  @HttpCode(200)
  @ApiOperation({
    summary: 'Claim the reward of a completed rewarded ad (idempotent)',
  })
  claim(
    @Session() s: SessionClaims,
    @Body() dto: ClaimRewardDto,
  ): Promise<GrantDto> {
    return this.service.claim(s, dto.impressionId);
  }

  @Get('pending')
  @ApiOperation({
    summary:
      'Grants not yet acknowledged by the game (re-delivered until acked)',
  })
  pending(@Session() s: SessionClaims): Promise<GrantDto[]> {
    return this.service.pending(s);
  }

  @Post('ack')
  @HttpCode(200)
  @ApiOperation({ summary: 'Mark grants as credited by the game' })
  ack(
    @Session() s: SessionClaims,
    @Body() dto: AckRewardsDto,
  ): Promise<{ acknowledged: number }> {
    return this.service.acknowledge(s, dto.grantIds);
  }
}

@Module({
  imports: [
    TypeOrmModule.forFeature([Grant, Impression, Campaign]),
    PostbacksModule,
  ],
  controllers: [RewardsController],
  providers: [RewardsService],
})
export class RewardsModule {}
