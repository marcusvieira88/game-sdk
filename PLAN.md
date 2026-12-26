# Game SDK: in-game ads SDK and API plan

We build a mobile-game ads SDK from scratch, to learn what a real one involves. A game studio drops in a Unity package, initializes it with an app key, and can then show **banner**, **interstitial** and **rewarded** ads. Ad content, configuration and reward grants come from our own **API**. Reward grants are credited by the game, not by the SDK.

- **Repo:** https://github.com/marcusvieira88/game-sdk (empty, user `marcusvieira88`). This is a monorepo holding both the Unity package and the API.
- **Local path:** `code/game-sdk`
- **First integration:** the dog game in `../unity-dog-game` (milestone S6)

---

## 1. Repository layout

```
game-sdk/
  unity/com.marcusvieira88.gamesdk/      <- UPM package (installable from a Git URL)
    package.json
    Runtime/
      GameSdk.cs                 public static facade (the only entry point)
      GameSdkConfig.cs           init options
      Public/                    SdkStatus, AdPlacement, AdInfo, RewardGrant, SdkError, events
      Internal/
        Http/                    ApiClient (UnityWebRequest), retry/backoff, JSON DTOs
        Threading/               MainThreadDispatcher
        Ads/                     AdLoader, AdCache (textures), AdStateMachine, FrequencyCapper
        Rendering/               AdOverlayCanvas, BannerView, InterstitialView, RewardedView (countdown + close)
        Tracking/                EventQueue (batched, persisted offline), Tracker
        Rewards/                 RewardPoller, GrantDeduplicator (last 128 ids, persisted)
        Storage/                 SecureishPrefs, IdentityStore (install id)
        Logging/                 SdkLogger (levels, OnLog event)
      Internal/Rendering/        UiKit + AdOverlay build all UI in code (no prefabs to import)
    Editor/
      GameSdkSettings.cs         ScriptableObject: app keys per platform, environment
      GameSdkSettingsWindow.cs   menu "Game SDK > Settings"
      BuildValidator.cs          warns on missing key or a dev URL in a release build
    Tests/Editor/                unit tests with a fake transport
    Tests/Runtime/               PlayMode: full flow against a mock server
    Samples~/BasicIntegration/   minimal scene that shows every ad type
    Documentation~/              integration-guide.md, api-reference.md
    CHANGELOG.md
  api/                                   <- backend (NestJS + TypeScript)
    src/
      main.ts                    bootstrap, global ValidationPipe, Swagger at /docs
      app.module.ts
      config/                    @nestjs/config, env validation
      auth/                      AppKeyGuard, SessionGuard (JWT via @nestjs/jwt)
      init/                      InitModule: controller, service, DTOs
      ads/                       AdsModule: ad selection, frequency caps
      events/                    EventsModule: batched, idempotent ingestion
      rewards/                   RewardsModule: claim, pending, ack
      postbacks/                 PostbacksModule: HMAC-signed S2S, retry via @nestjs/schedule
      admin/                     AdminModule: tiny HTML dashboard (basic auth)
      database/                  TypeORM entities, migrations, seed
    public/creatives/            generated demo ad images (fictional brands)
    test/                        Jest unit tests + supertest e2e (Nest defaults)
    openapi.json                 generated from @nestjs/swagger and committed (the SDK's contract)
  docs/
    architecture.md              diagrams + sequence flows
    sdk-design-notes.md          the "lessons learned" write-up
  .github/workflows/             API lint + tests, release tagging
```

The game installs the package with:
`https://github.com/marcusvieira88/game-sdk.git?path=/unity/com.marcusvieira88.gamesdk#v0.1.0`

---

## 2. Public SDK API (C#)

The API surface is kept small and stable. Everything public is in `GameSdk.*`, and everything else is `internal`.

```csharp
GameSdk.Initialize(new GameSdkConfig {
    AppKey   = "app_dogpark_dev",        // or taken from GameSdkSettings
    UserId   = "player-123",             // host-provided, optional
    Environment = SdkEnvironment.Development, // Development | Production | Custom(BaseUrl)
    LogLevel = SdkLogLevel.Info,
    ConsentGiven = true,                 // the host owns consent; false = contextual ads only
});

SdkStatus GameSdk.Status;                // NotInitialized | Initializing | Ready | Disabled(reason) | Error
bool GameSdk.IsAdReady(AdPlacement p);   // Banner | Interstitial | Rewarded
void GameSdk.LoadAd(AdPlacement p);      // preload (the SDK also auto-preloads)
void GameSdk.ShowBanner(RectTransform slot);
void GameSdk.HideBanner();
void GameSdk.ShowInterstitial();
void GameSdk.ShowRewarded(string rewardContext = null);
void GameSdk.TrackEvent(string name, IDictionary<string, object> props = null);
void GameSdk.AcknowledgeGrant(string grantId); // tells the SDK the host credited it

// Events (always raised on the Unity main thread)
event Action<SdkStatus>   OnStatusChanged;
event Action<AdInfo>      OnAdLoaded, OnAdShown, OnAdClicked, OnAdClosed;
event Action<AdPlacement, SdkError> OnAdFailed;
event Action<RewardGrant> OnRewardGrantRequested; // host credits it, then AcknowledgeGrant
event Action<SdkError>    OnError;
event Action<SdkLogLevel, string> OnLog;
```

**Reward contract:** a grant is delivered *at least once*. The host must de-duplicate by `RewardGrant.Id`, credit the reward, and call `AcknowledgeGrant`. Unacknowledged grants are re-delivered on the next poll or app launch. The server's record is authoritative.

---

## 3. API (backend)

**Stack:** **NestJS 11 + TypeScript** on Node 22. TypeORM with SQLite (`better-sqlite3`), `class-validator` DTOs, `@nestjs/swagger` for the OpenAPI spec, `@nestjs/throttler` for rate limiting, Jest + supertest for tests.

**Hosting:** your own Mac only. Run it with `npm run start:dev` at `http://localhost:3000`; the SDK's `Development` environment points there. No Docker or cloud deploy for now.

| Method | Path | Purpose |
|---|---|---|
| POST | `/v1/init` | `{appKey, installId, userId?, platform, sdkVersion, consent}` → `{sessionToken, config}`, where `config` = `{enabled, placements{…}, frequencyCaps, pollIntervalSec, minSdkVersion}` (remote config, kill switch) |
| GET | `/v1/ads?placement=rewarded` | Picks a creative (campaign weight, caps, targeting), creates an `impressionId`, and returns `{adId, impressionId, type, imageUrl, title, body, cta, clickUrl, durationSec, reward?}`. Returns 204 for no fill |
| POST | `/v1/events` | Batched `impression`, `viewable`, `click`, `complete`, `close`, `custom`. Idempotent per `eventId` |
| POST | `/v1/rewards/claim` | `{impressionId}` → server checks that `complete` was logged and isn't claimed yet, then creates a grant |
| GET | `/v1/rewards/pending` | Unacknowledged grants for this install/user (polled in the foreground) |
| POST | `/v1/rewards/ack` | `{grantIds[]}` |
| POST | *(outbound)* game postback URL | Optional server-to-server reward postback, HMAC-SHA256 signed, with retries. A local `/dev/postback-sink` logs it for demos |
| GET | `/admin` | Tiny HTML dashboard: apps, campaigns, impressions, CTR, completion and grants (basic auth) |

**Data model:** `apps`, `campaigns`, `creatives`, `installs`, `sessions`, `impressions`, `events`, `grants`, `postback_attempts`.

**Seed data:** 1 app (`app_dogpark_dev`) and about 6 fictional advertisers (a dog food brand, a pet toy shop, a puzzle game and so on) with generated banner, interstitial and rewarded creatives.

**Auth:** an `X-App-Key` header on `/init` returns a short-lived session token (JWT) used for every other call. Rate limiting is per install.

---

## 4. Key flows

**Init:** the SDK reads settings, loads or creates an `installId`, and calls `POST /v1/init`. On success it applies the remote config (honoring the kill switch), moves to `Ready` and preloads each enabled placement. On failure it retries with exponential backoff (cap 60 s), status stays `Initializing`, and it never throws into the host.

**Rewarded ad:**
1. The host calls `ShowRewarded()`.
2. The overlay shows the creative with a countdown, and the SDK tracks `impression` and `viewable`.
3. The countdown ends and the SDK tracks `complete`.
4. The user closes the ad, the SDK raises `OnAdClosed` and calls `POST /rewards/claim`.
5. The server creates a grant.
6. The SDK raises `OnRewardGrantRequested`, the host credits it, then the host calls `AcknowledgeGrant`, which sends `POST /rewards/ack`.

If the app is killed between steps 5 and 6, the grant shows up again via `/rewards/pending` on the next launch.

**Event tracking:** events queue in memory, flush every 10 s or at 20 events, are persisted to disk when the app pauses, and are retried with backoff. Server-side `eventId` makes retries safe.

---

## 5. SDK engineering concerns (the point of the exercise)

- **Never crash or block the host:** every public method is wrapped in try/catch, errors are reported via `OnError`, and there's no work on the main thread beyond UI.
- **Threading:** all network work runs through UnityWebRequest coroutines on a hidden `DontDestroyOnLoad` runner, and callbacks are marshalled to the main thread.
- **Zero third-party dependencies:** a ~250-line built-in JSON reader/writer (JsonUtility can't handle nulls or dictionaries), so there's no Newtonsoft version clash with the host. UI is built in code, so there are no prefabs, fonts or sprites to import.
- **Isolation:** the SDK uses its own canvas (high sort order) and its own EventSystem check. It never touches the host's scenes or time scale, and pauses audio only if the host opts in.
- **Versioning:** semver, CHANGELOG, `sdkVersion` sent on every request, and a server-side `minSdkVersion` gate.
- **Privacy:** no PII collected, consent flag passed through, a random `installId` (no device ID by default), and a data-collection section in the docs.
- **Size and performance:** lazy texture loading with an LRU cache cap, and no allocations in Update.
- **Testability:** an `ITransport` abstraction, so unit tests use a fake while PlayMode tests use a local mock server.
- **Developer experience:** a Settings window, a sample scene, clear logs (`[GameSdk]`), a build validator, and an integration guide that takes 10 minutes.

---

## 6. Milestones (all done: v0.1.0)

| # | Milestone | Done when |
|---|---|---|
| S0 | **Repo setup:** monorepo skeleton, README, Nest app scaffold (`nest new api`), CI | CI runs |
| S1 | **API core:** init, ads and events modules, TypeORM entities, seed, generated creatives, Swagger, tests | `curl` flow works, Jest green, `/docs` shows the API |
| S2 | **API rewards and admin:** claim, pending, ack, HMAC postbacks, admin dashboard | A full rewarded flow is visible in the dashboard |
| S3 | **SDK foundation:** package skeleton, facade, config, Settings window, ApiClient, dispatcher, logger, init plus status | The sample scene reaches `Ready` against the local API |
| S4 | **Ad rendering:** loader, cache, overlay, banner, interstitial and rewarded views, frequency caps | All 3 formats display in the sample |
| S5 | **Tracking and rewards:** event queue, claim/poll/ack, de-duplication, offline persistence, tests | Killing the app mid-reward still grants exactly once |
| S6 | **Integrate into the dog game:** add the package via Git URL, implement `IRewardSink`, 2x boost button, banner in Collection, interstitial every 3rd unlock | Watching a rewarded ad doubles points for 60 s |
| S7 | **Docs and release:** integration guide, API reference, design notes, tag `v0.1.0` | A fresh project integrates the SDK using only the docs |

---

## 7. Decisions
- **API:** NestJS + TypeScript.
- **Hosting:** local only (`localhost:3000` on your Mac).
- **Platform:** the SDK is tested in the macOS editor and a macOS build. Native Android or iOS layers are out of scope for now.
