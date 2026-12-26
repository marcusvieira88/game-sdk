# Game SDK API

NestJS + TypeScript backend for the in-game ads SDK. It runs locally on your Mac, stores data in SQLite and serves procedurally generated ad creatives.

```bash
cd api
npm install
cp .env.example .env        # optional, defaults work out of the box
npm run start:dev           # http://localhost:3000
```

| URL | What |
| --- | --- |
| `http://localhost:3000/docs` | Swagger UI (also exported to [`openapi.json`](openapi.json) via `npm run openapi`) |
| `http://localhost:3000/admin` | Dashboard: installs, fill, impressions, clicks, completes, grants (basic auth `admin` / `admin`) |
| `http://localhost:3000/dev/postback-sink` | Development receiver that verifies and lists reward postbacks |
| `http://localhost:3000/health` | Liveness probe |

On first boot the API seeds one app, **Pawfect Park** (app key `app_dogpark_dev`), with six fictional advertisers, and renders their PNG creatives into `public/creatives/`. Delete `data/` to reset the database.

## Request flow

```
SDK                                   API
 │ POST /v1/init  (X-App-Key)          │  validate key + SDK version, upsert install
 │ ◄── sessionToken (JWT, 1h) + config │  kill switch, placement intervals, poll/flush timings
 │                                     │
 │ GET /v1/ads?placement=rewarded      │  frequency cap → weighted pick → impression row
 │ ◄── ad (creative URL, reward, TTL)  │  204 = no fill
 │                                     │
 │ POST /v1/events [impression, …]     │  batched, idempotent by eventId, ownership checked
 │ POST /v1/events [complete]          │
 │                                     │
 │ POST /v1/rewards/claim              │  only completed, unexpired rewarded impressions
 │ ◄── grant                           │  idempotent: same impression → same grant
 │                                     │  ──► signed postback to the game server (retries w/ backoff)
 │ GET  /v1/rewards/pending            │  grants are re-delivered until acknowledged
 │ POST /v1/rewards/ack                │
```

### Rewards are at-least-once

A reward can be delivered more than once: on the claim response, by the pending poll after a crash, and by the server postback. The game de-duplicates by **grant id** and then acknowledges it. The server's record is the source of truth.

### Postback signature

```
X-Timestamp: 1767000000
X-Signature: sha256=HEX(HMAC_SHA256(postbackSecret, "<X-Timestamp>.<raw body>"))
```

Reject requests whose timestamp is more than about 5 minutes old, and compare signatures in constant time. See `verifySignature` in `src/common/util.ts`.

## Error codes

| Status | Meaning |
| --- | --- |
| 400 | Validation failed (body or query) |
| 401 | Missing or invalid app key or session token |
| 404 | Unknown impression, or the impression is not rewarded |
| 409 | Rewarded ad not completed, impression expired, or campaign has no reward |
| 426 | SDK version below the app's `minSdkVersion` |
| 429 | Rate limited (600 requests per minute per IP) |

## Code map

```
src/
  main.ts                 bootstrap: validation, swagger, static creatives
  app.module.ts           wiring + /health
  auth/                   session JWT guard and @Session() decorator
  init/ ads/ events/      SDK-facing endpoints
  rewards/ postbacks/     grants, signed server-to-server callbacks with retry
  admin/                  HTML dashboard + stats JSON
  creatives/              tiny SDF rasteriser + PNG encoder (no image dependencies)
  database/               TypeORM entities (SQLite) and seed data
```

## Tests

```bash
npm test          # unit tests
npm run test:e2e  # full flow against an in-memory database
npm run lint
```
