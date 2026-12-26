import { Controller, Get, Module } from '@nestjs/common';
import { ConfigModule, ConfigService } from '@nestjs/config';
import { APP_GUARD } from '@nestjs/core';
import { JwtModule } from '@nestjs/jwt';
import { ScheduleModule } from '@nestjs/schedule';
import { ApiTags } from '@nestjs/swagger';
import { ThrottlerGuard, ThrottlerModule } from '@nestjs/throttler';
import { TypeOrmModule } from '@nestjs/typeorm';
import { mkdirSync } from 'fs';
import { dirname } from 'path';
import { AdminModule } from './admin/admin.module';
import { AdsModule } from './ads/ads.module';
import { App, Campaign, Creative, ENTITIES, Offer } from './database/entities';
import { SeedService } from './database/seed';
import { EventsModule } from './events/events.module';
import { InitModule } from './init/init.module';
import { OffersModule } from './offers/offers.module';
import { PostbacksModule } from './postbacks/postbacks.module';
import { RewardsModule } from './rewards/rewards.module';

@ApiTags('ops')
@Controller('health')
export class HealthController {
  @Get()
  health() {
    return { status: 'ok', time: new Date().toISOString() };
  }
}

@Module({
  imports: [
    ConfigModule.forRoot({ isGlobal: true }),
    TypeOrmModule.forRootAsync({
      inject: [ConfigService],
      useFactory: (config: ConfigService) => {
        const database = config.get<string>('DB_PATH', 'data/gamesdk.sqlite');
        if (database !== ':memory:')
          mkdirSync(dirname(database), { recursive: true });
        return {
          type: 'better-sqlite3' as const,
          database,
          entities: ENTITIES,
          // Local learning project: the schema follows the entities automatically.
          synchronize: true,
        };
      },
    }),
    TypeOrmModule.forFeature([App, Campaign, Creative, Offer]),
    JwtModule.registerAsync({
      global: true,
      inject: [ConfigService],
      useFactory: (config: ConfigService) => ({
        secret: config.get<string>('JWT_SECRET', 'dev-secret-change-me'),
      }),
    }),
    ThrottlerModule.forRoot([{ ttl: 60_000, limit: 600 }]),
    ScheduleModule.forRoot(),
    InitModule,
    AdsModule,
    EventsModule,
    RewardsModule,
    PostbacksModule,
    AdminModule,
    OffersModule,
  ],
  controllers: [HealthController],
  providers: [SeedService, { provide: APP_GUARD, useClass: ThrottlerGuard }],
})
export class AppModule {}
