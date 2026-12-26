import {
  CanActivate,
  Controller,
  ExecutionContext,
  Get,
  Header,
  Injectable,
  Module,
  UnauthorizedException,
  UseGuards,
} from '@nestjs/common';
import { ConfigService } from '@nestjs/config';
import { ApiExcludeController } from '@nestjs/swagger';
import { InjectDataSource, TypeOrmModule } from '@nestjs/typeorm';
import { Request, Response } from 'express';
import { DataSource } from 'typeorm';

/** HTTP basic auth for the admin pages (ADMIN_USER / ADMIN_PASSWORD). */
@Injectable()
export class BasicAuthGuard implements CanActivate {
  constructor(private readonly config: ConfigService) {}

  canActivate(ctx: ExecutionContext): boolean {
    const req = ctx.switchToHttp().getRequest<Request>();
    const res = ctx.switchToHttp().getResponse<Response>();
    const [scheme, encoded] = (req.headers.authorization ?? '').split(' ');
    const [user, pass] = Buffer.from(encoded ?? '', 'base64')
      .toString()
      .split(':');
    if (
      scheme === 'Basic' &&
      user === this.config.get('ADMIN_USER', 'admin') &&
      pass === this.config.get('ADMIN_PASSWORD', 'admin')
    )
      return true;
    res.setHeader('WWW-Authenticate', 'Basic realm="game-sdk admin"');
    throw new UnauthorizedException();
  }
}

export interface CampaignStats {
  id: string;
  advertiser: string;
  served: number;
  impressions: number;
  clicks: number;
  completes: number;
  grants: number;
}

export interface DashboardStats {
  installs: number;
  sessionsToday: number;
  campaigns: CampaignStats[];
  placements: Array<{ placement: string; served: number; impressions: number }>;
  offers: Array<{
    id: string;
    game: string;
    started: number;
    completed: number;
    stepsReached: number;
    paidOut: number;
  }>;
  recentGrants: Array<{
    id: string;
    installId: string;
    rewardType: string;
    amount: number;
    status: string;
    createdAt: string;
  }>;
  postbacks: Array<{
    grantId: string;
    status: string;
    attempts: number;
    responseStatus: number | null;
    lastError: string | null;
  }>;
}

@ApiExcludeController()
@UseGuards(BasicAuthGuard)
@Controller('admin')
export class AdminController {
  constructor(@InjectDataSource() private readonly db: DataSource) {}

  @Get('api/stats')
  async stats(): Promise<DashboardStats> {
    const q = <T>(sql: string): Promise<T> => this.db.query<T>(sql);
    const [{ n: installs }] = await q<Array<{ n: number }>>(
      'SELECT COUNT(*) AS n FROM installs',
    );
    const [{ n: sessionsToday }] = await q<Array<{ n: number }>>(
      "SELECT COUNT(*) AS n FROM installs WHERE lastSeenAt >= datetime('now', '-1 day')",
    );
    const campaigns = await q<CampaignStats[]>(`
      SELECT c.id, c.advertiser,
        COUNT(i.id) AS served,
        COUNT(i.impressedAt) AS impressions,
        COUNT(i.clickedAt) AS clicks,
        COUNT(i.completedAt) AS completes,
        (SELECT COUNT(*) FROM grants g JOIN impressions i2 ON i2.id = g.impressionId WHERE i2.campaignId = c.id) AS grants
      FROM campaigns c LEFT JOIN impressions i ON i.campaignId = c.id
      GROUP BY c.id ORDER BY served DESC`);
    const placements = await q<DashboardStats['placements']>(`
      SELECT placement, COUNT(*) AS served, COUNT(impressedAt) AS impressions FROM impressions GROUP BY placement`);
    const offers = await q<DashboardStats['offers']>(`
      SELECT o.id, o.game,
        (SELECT COUNT(*) FROM offer_progress p WHERE p.offerId = o.id) AS started,
        (SELECT COUNT(*) FROM offer_progress p WHERE p.offerId = o.id AND p.completedAt IS NOT NULL) AS completed,
        (SELECT COUNT(*) FROM grants g JOIN offer_progress p ON g.impressionId LIKE p.id || ':%' WHERE p.offerId = o.id) AS stepsReached,
        (SELECT COALESCE(SUM(g.amount), 0) FROM grants g JOIN offer_progress p ON g.impressionId LIKE p.id || ':%' WHERE p.offerId = o.id) AS paidOut
      FROM offers o ORDER BY o.weight DESC`);
    const recentGrants = await q<DashboardStats['recentGrants']>(
      'SELECT id, installId, rewardType, amount, status, createdAt FROM grants ORDER BY createdAt DESC LIMIT 15',
    );
    const postbacks = await q<DashboardStats['postbacks']>(
      'SELECT grantId, status, attempts, responseStatus, lastError FROM postback_attempts ORDER BY id DESC LIMIT 15',
    );
    return {
      installs,
      sessionsToday,
      campaigns,
      placements,
      offers,
      recentGrants,
      postbacks,
    };
  }

  @Get()
  @Header('Content-Type', 'text/html; charset=utf-8')
  async page(): Promise<string> {
    return renderDashboard(await this.stats());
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
const pct = (a: number, b: number) =>
  b > 0 ? `${((a / b) * 100).toFixed(1)}%` : '–';

function renderDashboard(s: DashboardStats): string {
  const totals = s.campaigns.reduce(
    (t, c) => ({
      served: t.served + c.served,
      imp: t.imp + c.impressions,
      clicks: t.clicks + c.clicks,
      grants: t.grants + c.grants,
    }),
    { served: 0, imp: 0, clicks: 0, grants: 0 },
  );
  // Every reached offer goal is a grant too.
  const allGrants =
    totals.grants + s.offers.reduce((n, o) => n + Number(o.stepsReached), 0);
  const tile = (label: string, value: string) =>
    `<div class="tile"><div class="v">${value}</div><div class="l">${label}</div></div>`;
  return `<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Game SDK admin</title><meta http-equiv="refresh" content="10">
<style>
:root{--bg:#f6f4ef;--card:#fff;--ink:#2d2a26;--soft:#7a7368;--line:#e7e2d8;--accent:#e8743b}
@media (prefers-color-scheme:dark){:root{--bg:#1c1b19;--card:#262421;--ink:#efeae2;--soft:#a39b8f;--line:#3a3732}}
body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.45 system-ui,-apple-system,sans-serif}
main{max-width:1100px;margin:0 auto;padding:24px 16px}h1{font-size:22px;margin:0 0 4px}p.sub{color:var(--soft);margin:0 0 20px}
.tiles{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:12px;margin-bottom:20px}
.tile,.card{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:14px 16px}
.tile .v{font-size:26px;font-weight:650;font-variant-numeric:tabular-nums}.tile .l{color:var(--soft);font-size:13px}
.card{margin-bottom:16px;overflow-x:auto}h2{font-size:15px;margin:0 0 10px}
table{border-collapse:collapse;width:100%;font-variant-numeric:tabular-nums}th,td{text-align:left;padding:7px 8px;border-bottom:1px solid var(--line);white-space:nowrap}
th{color:var(--soft);font-weight:550;font-size:13px}td.n,th.n{text-align:right}
.pill{padding:2px 8px;border-radius:99px;font-size:12px;background:var(--line)}.ok{color:#2f9e57}.bad{color:#d64545}
</style></head><body><main>
<h1>Game SDK admin</h1><p class="sub">Live numbers from the local API. Refreshes every 10 s.</p>
<div class="tiles">${tile('Installs', String(s.installs))}${tile('Active (24 h)', String(s.sessionsToday))}${tile('Ads served', String(totals.served))}${tile('Impressions', String(totals.imp))}${tile('CTR', pct(totals.clicks, totals.imp))}${tile('Rewards granted', String(allGrants))}</div>
<div class="card"><h2>Campaigns</h2><table><tr><th>Advertiser</th><th class="n">Served</th><th class="n">Impressions</th><th class="n">Clicks</th><th class="n">CTR</th><th class="n">Completes</th><th class="n">Grants</th></tr>
${s.campaigns.map((c) => `<tr><td>${esc(c.advertiser)}</td><td class="n">${c.served}</td><td class="n">${c.impressions}</td><td class="n">${c.clicks}</td><td class="n">${pct(c.clicks, c.impressions)}</td><td class="n">${c.completes}</td><td class="n">${c.grants}</td></tr>`).join('')}</table></div>
<div class="card"><h2>Placements</h2><table><tr><th>Placement</th><th class="n">Served</th><th class="n">Impressions</th><th class="n">Show rate</th></tr>
${s.placements.map((p) => `<tr><td>${esc(p.placement)}</td><td class="n">${p.served}</td><td class="n">${p.impressions}</td><td class="n">${pct(p.impressions, p.served)}</td></tr>`).join('') || '<tr><td colspan="4">No ads served yet</td></tr>'}</table></div>
<div class="card"><h2>Offer wall</h2><table><tr><th>Game</th><th class="n">Started</th><th class="n">Goals reached</th><th class="n">Completed</th><th class="n">Paid out</th></tr>
${s.offers.map((o) => `<tr><td>${esc(o.game)}</td><td class="n">${o.started}</td><td class="n">${o.stepsReached}</td><td class="n">${o.completed}</td><td class="n">${Number(o.paidOut).toLocaleString('en-US')}</td></tr>`).join('') || '<tr><td colspan="5">No offers</td></tr>'}</table></div>
<div class="card"><h2>Recent reward grants</h2><table><tr><th>Grant</th><th>Install</th><th>Reward</th><th class="n">Amount</th><th>Status</th><th>Created</th></tr>
${s.recentGrants.map((g) => `<tr><td>${esc(g.id.slice(0, 16))}…</td><td>${esc(g.installId.slice(0, 12))}…</td><td>${esc(g.rewardType)}</td><td class="n">${g.amount}</td><td><span class="pill">${esc(g.status)}</span></td><td>${esc(g.createdAt)}</td></tr>`).join('') || '<tr><td colspan="6">None yet</td></tr>'}</table></div>
<div class="card"><h2>Reward postbacks</h2><table><tr><th>Grant</th><th>Status</th><th class="n">Attempts</th><th class="n">HTTP</th><th>Last error</th></tr>
${s.postbacks.map((p) => `<tr><td>${esc(p.grantId.slice(0, 16))}…</td><td class="${p.status === 'delivered' ? 'ok' : p.status === 'failed' ? 'bad' : ''}">${esc(p.status)}</td><td class="n">${p.attempts}</td><td class="n">${esc(p.responseStatus ?? '')}</td><td>${esc(p.lastError ?? '')}</td></tr>`).join('') || '<tr><td colspan="5">None yet</td></tr>'}</table></div>
</main></body></html>`;
}

@Module({
  imports: [TypeOrmModule.forFeature([])],
  controllers: [AdminController],
  providers: [BasicAuthGuard],
})
export class AdminModule {}
