import {
  Body,
  Controller,
  Headers,
  HttpCode,
  HttpException,
  Injectable,
  Module,
  Post,
  UnauthorizedException,
} from '@nestjs/common';
import { ConfigService } from '@nestjs/config';
import { JwtService } from '@nestjs/jwt';
import { ApiHeader, ApiOperation, ApiTags } from '@nestjs/swagger';
import { InjectRepository, TypeOrmModule } from '@nestjs/typeorm';
import {
  IsBoolean,
  IsIn,
  IsNotEmpty,
  IsOptional,
  IsString,
  Matches,
  MaxLength,
} from 'class-validator';
import { Repository } from 'typeorm';
import { compareSemver } from '../common/util';
import { App, Install } from '../database/entities';

export class InitRequestDto {
  /** Random id the SDK generates once per installation. */
  @IsString() @IsNotEmpty() @MaxLength(64) installId!: string;
  /** Optional id the game uses for the player (echoed in postbacks). */
  @IsOptional() @IsString() @MaxLength(128) userId?: string;
  @IsIn(['macos', 'windows', 'linux', 'android', 'ios', 'editor', 'webgl'])
  platform!: string;
  @Matches(/^\d+\.\d+\.\d+(-[\w.]+)?$/) sdkVersion!: string;
  /** Whether the player consented to personalised ads. The host app owns consent. */
  @IsBoolean() consent!: boolean;
}

export interface PlacementConfig {
  enabled: boolean;
  /** Banner: seconds between refreshes. Interstitial: minimum seconds between two shows. */
  intervalSec: number;
}

export interface SdkRemoteConfig {
  enabled: boolean;
  disabledReason: string | null;
  placements: Record<'banner' | 'interstitial' | 'rewarded', PlacementConfig>;
  /** The full-page offer wall ("play games, earn rewards"). */
  offerwall: { enabled: boolean };
  rewardPollIntervalSec: number;
  eventFlushIntervalSec: number;
  eventBatchSize: number;
  minSdkVersion: string;
}

export interface InitResponse {
  sessionToken: string;
  expiresInSec: number;
  serverTime: string;
  config: SdkRemoteConfig;
}

const SESSION_TTL_SEC = 60 * 60;

@Injectable()
export class InitService {
  constructor(
    @InjectRepository(App) private readonly apps: Repository<App>,
    @InjectRepository(Install) private readonly installs: Repository<Install>,
    private readonly jwt: JwtService,
    private readonly config: ConfigService,
  ) {}

  async init(
    appKey: string | undefined,
    dto: InitRequestDto,
  ): Promise<InitResponse> {
    if (!appKey) throw new UnauthorizedException('Missing X-App-Key header');
    const app = await this.apps.findOne({ where: { key: appKey } });
    if (!app) throw new UnauthorizedException('Unknown app key');

    if (compareSemver(dto.sdkVersion, app.minSdkVersion) < 0) {
      throw new HttpException(
        `SDK ${dto.sdkVersion} is too old for this app; minimum is ${app.minSdkVersion}`,
        426,
      );
    }

    const now = new Date();
    const existing = await this.installs.findOne({
      where: { id: dto.installId },
    });
    if (existing && existing.appId !== app.id)
      throw new UnauthorizedException('Install belongs to another app');
    await this.installs.save({
      ...(existing ?? { firstSeenAt: now }),
      id: dto.installId,
      appId: app.id,
      userId: dto.userId ?? null,
      platform: dto.platform,
      sdkVersion: dto.sdkVersion,
      consent: dto.consent,
      lastSeenAt: now,
    });

    const sessionToken = await this.jwt.signAsync(
      { sub: dto.installId, appId: app.id, userId: dto.userId ?? null },
      { expiresIn: SESSION_TTL_SEC },
    );

    const dev = this.config.get('NODE_ENV') !== 'production';
    return {
      sessionToken,
      expiresInSec: SESSION_TTL_SEC,
      serverTime: now.toISOString(),
      config: {
        enabled: app.enabled,
        disabledReason: app.enabled ? null : 'disabled_by_server',
        placements: {
          banner: { enabled: true, intervalSec: 30 },
          interstitial: { enabled: true, intervalSec: dev ? 20 : 90 },
          rewarded: { enabled: true, intervalSec: 0 },
        },
        offerwall: { enabled: app.enabled },
        rewardPollIntervalSec: 30,
        eventFlushIntervalSec: 10,
        eventBatchSize: 20,
        minSdkVersion: app.minSdkVersion,
      },
    };
  }
}

@ApiTags('sdk')
@Controller('v1/init')
export class InitController {
  constructor(private readonly service: InitService) {}

  @Post()
  @HttpCode(200)
  @ApiOperation({
    summary: 'Start an SDK session: returns a session token and remote config',
  })
  @ApiHeader({ name: 'X-App-Key', required: true, example: 'app_dogpark_dev' })
  init(
    @Headers('x-app-key') appKey: string | undefined,
    @Body() dto: InitRequestDto,
  ): Promise<InitResponse> {
    return this.service.init(appKey, dto);
  }
}

@Module({
  imports: [TypeOrmModule.forFeature([App, Install])],
  controllers: [InitController],
  providers: [InitService],
})
export class InitModule {}
