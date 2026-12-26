import {
  Body,
  Controller,
  HttpCode,
  Injectable,
  Module,
  Post,
  UseGuards,
} from '@nestjs/common';
import { ApiBearerAuth, ApiOperation, ApiTags } from '@nestjs/swagger';
import { InjectRepository, TypeOrmModule } from '@nestjs/typeorm';
import { Type } from 'class-transformer';
import {
  ArrayMaxSize,
  IsArray,
  IsIn,
  IsISO8601,
  IsObject,
  IsOptional,
  IsString,
  MaxLength,
  ValidateNested,
} from 'class-validator';
import { In, Repository } from 'typeorm';
import { Session, SessionGuard } from '../auth/auth';
import type { SessionClaims } from '../auth/auth';
import { EventRecord, Impression } from '../database/entities';

export const EVENT_TYPES = [
  'impression',
  'viewable',
  'click',
  'complete',
  'close',
  'custom',
] as const;
export type EventType = (typeof EVENT_TYPES)[number];

export class TrackEventDto {
  /** Client-generated unique id; resending the same id is a no-op. */
  @IsString() @MaxLength(64) eventId!: string;
  @IsIn(EVENT_TYPES) type!: EventType;
  @IsOptional() @IsString() impressionId?: string;
  /** For custom events. */
  @IsOptional() @IsString() @MaxLength(64) name?: string;
  @IsOptional() @IsObject() props?: Record<string, unknown>;
  @IsOptional() @IsISO8601() ts?: string;
}

export class TrackEventsDto {
  @IsArray()
  @ArrayMaxSize(100)
  @ValidateNested({ each: true })
  @Type(() => TrackEventDto)
  events!: TrackEventDto[];
}

export interface TrackEventsResponse {
  accepted: number;
  duplicates: number;
  rejected: number;
}

const LIFECYCLE_FIELD: Partial<Record<EventType, keyof Impression>> = {
  impression: 'impressedAt',
  viewable: 'viewableAt',
  click: 'clickedAt',
  complete: 'completedAt',
  close: 'closedAt',
};

@Injectable()
export class EventsService {
  constructor(
    @InjectRepository(EventRecord)
    private readonly events: Repository<EventRecord>,
    @InjectRepository(Impression)
    private readonly impressions: Repository<Impression>,
  ) {}

  async track(
    session: SessionClaims,
    batch: TrackEventDto[],
  ): Promise<TrackEventsResponse> {
    const result: TrackEventsResponse = {
      accepted: 0,
      duplicates: 0,
      rejected: 0,
    };
    if (batch.length === 0) return result;

    const known = new Set(
      (
        await this.events.find({
          where: { eventId: In(batch.map((e) => e.eventId)) },
          select: ['eventId'],
        })
      ).map((e) => e.eventId),
    );

    const now = new Date();
    for (const e of batch) {
      if (known.has(e.eventId)) {
        result.duplicates++;
        continue;
      }
      let impression: Impression | null = null;
      if (e.impressionId) {
        impression = await this.impressions.findOne({
          where: { id: e.impressionId, installId: session.sub },
        });
        if (!impression) {
          result.rejected++;
          continue;
        }
      } else if (e.type !== 'custom') {
        result.rejected++; // lifecycle events must reference an impression
        continue;
      }

      await this.events.insert({
        eventId: e.eventId,
        installId: session.sub,
        impressionId: e.impressionId ?? null,
        type: e.type,
        name: e.name ?? null,
        props: (e.props ?? null) as never,
        clientTs: e.ts ? new Date(e.ts) : null,
      });
      known.add(e.eventId);

      const field = LIFECYCLE_FIELD[e.type];
      if (impression && field && impression[field] == null) {
        await this.impressions.update({ id: impression.id }, { [field]: now });
      }
      result.accepted++;
    }
    return result;
  }
}

@ApiTags('sdk')
@ApiBearerAuth()
@UseGuards(SessionGuard)
@Controller('v1/events')
export class EventsController {
  constructor(private readonly service: EventsService) {}

  @Post()
  @HttpCode(200)
  @ApiOperation({
    summary: 'Send a batch of tracking events (idempotent per eventId)',
  })
  track(
    @Session() session: SessionClaims,
    @Body() dto: TrackEventsDto,
  ): Promise<TrackEventsResponse> {
    return this.service.track(session, dto.events);
  }
}

@Module({
  imports: [TypeOrmModule.forFeature([EventRecord, Impression])],
  controllers: [EventsController],
  providers: [EventsService],
})
export class EventsModule {}
