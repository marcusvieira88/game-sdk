# Game SDK

A from-scratch, learning-oriented **in-game ads SDK** for Unity, and the **API** behind it.

The SDK shows banner, interstitial and rewarded ads inside a game, tracks impressions and clicks, and delivers rewards to the player reliably, even through crashes and lost connections. The first game to use it is [Pawfect Park](https://github.com/marcusvieira88/unity-dog-game), a dog-petting game. All screenshots below are from that game.

| Rewarded ad | Reward earned |
| --- | --- |
| ![Rewarded ad with countdown](docs/images/rewarded.png) | ![Rewarded ad completed](docs/images/rewarded_done.png) |

| Interstitial ad | Banner ad (in a slot the game provides) |
| --- | --- |
| ![Interstitial ad](docs/images/interstitial.png) | ![Banner at the bottom of a game screen](docs/images/collection_banner.png) |

| "Watch ad" button driven by the SDK | API dashboard |
| --- | --- |
| ![Game screen with a WATCH AD button](docs/images/park.png) | ![Admin dashboard](docs/images/dashboard.png) |

| Folder | What |
| --- | --- |
| [`api/`](api) | NestJS + TypeScript backend: sessions, ad serving, events, rewards, signed postbacks, admin dashboard |
| [`unity/com.marcusvieira88.gamesdk/`](unity/com.marcusvieira88.gamesdk) | Unity package (UPM): the SDK. No third-party dependencies |
| [`unity/SdkSandbox/`](unity/SdkSandbox) | Unity project used to develop and test the package |
| [`docs/`](docs) | [Architecture](docs/architecture.md) and [design notes](docs/sdk-design-notes.md) (lessons learned) |

---

## Architecture

```mermaid
flowchart LR
  subgraph Game["Unity game"]
    Code["Game code<br/>or an ads bridge"]
  end
  subgraph SDK["Unity package (the SDK)"]
    Facade["GameSdk<br/>public facade"]
    Core["SdkCore<br/>state machine"]
    Cache["AdCache"]
    Queue["EventQueue"]
    Rewards["RewardManager"]
    Overlay["AdOverlay<br/>ad UI"]
    Api["ApiClient"]
  end
  subgraph Server["API (NestJS)"]
    Init["POST /v1/init"]
    Ads["GET /v1/ads"]
    Events["POST /v1/events"]
    Rw["/v1/rewards/*"]
    DB[("SQLite")]
    PB["Postback worker"]
    Admin["/admin dashboard"]
  end
  GS["Game's server<br/>(optional)"]

  Code --> Facade --> Core
  Core --> Cache & Queue & Rewards & Overlay
  Cache & Queue & Rewards --> Api
  Api -- "HTTP + JSON" --> Init & Ads & Events & Rw
  Init & Ads & Events & Rw --> DB
  Admin --> DB
  Rw --> PB -- "HMAC-signed POST" --> GS
```

### SDK components

| Component | Responsibility |
| --- | --- |
| `GameSdk` | The only public entry point. Never throws; reports problems through events. Raises events on the main thread |
| `SdkCore` | Lifecycle (`Initializing` → `Ready` / `Disabled` / `Error`), sessions, show flows, frequency caps, banner rotation |
| `AdCache` | Keeps one ad per placement ready. Preloads, retries with backoff, pauses after no-fill, drops expired ads |
| `AdOverlay` | Draws ads with uGUI built in code: full-screen card with countdown, skip and progress; banners inside a game `RectTransform` |
| `EventQueue` | Batches tracking events, persists them to disk, resends safely (each event has an id) |
| `RewardManager` | Claims rewards, raises them to the game, sends acknowledgements, polls for undelivered rewards |
| `ApiClient` + `ITransport` | REST calls over `UnityWebRequest`; refreshes the session on 401. Tests swap in a fake transport |
| Settings window, build validator | *Tools > Game SDK > Settings* with a connection test; warnings at build time |

Everything below `GameSdk` is plain C# driven by a per-frame `Tick()`, with network, storage, time and UI injected. The whole SDK runs in fast unit tests with fakes. See [docs/architecture.md](docs/architecture.md).

### API components

| Endpoint | Purpose |
| --- | --- |
| `POST /v1/init` | App key + install id → session token (JWT) + remote config (kill switch, intervals, timings). Enforces a minimum SDK version |
| `GET /v1/ads?placement=` | Picks a campaign (weight, hourly cap), creates an impression, returns the creative. `204` = no ad |
| `POST /v1/events` | Batched impression, viewable, click, complete, close and custom events. Duplicates are ignored |
| `POST /v1/rewards/claim` | Turns a *completed* rewarded impression into a grant. Same impression, same grant |
| `GET /v1/rewards/pending`, `POST /v1/rewards/ack` | Redelivery of grants until the game acknowledges them |
| Postback worker | Sends each grant to the game's server, signed with HMAC-SHA256, with retries |
| `/admin`, `/docs` | Live dashboard (basic auth) and Swagger API reference |

---

## How an ad works

### Ad lifecycle inside the SDK

```mermaid
stateDiagram-v2
  [*] --> Empty
  Empty --> Loading: placement wanted
  Loading --> Ready: ad + image downloaded
  Loading --> Empty: no fill (wait 30 s) or error (backoff)
  Ready --> Empty: expired
  Ready --> Showing: Show...()
  Showing --> Empty: closed, next ad preloads
```

### What the player sees and what gets tracked

```mermaid
flowchart LR
  Show["Ad appears"] -->|impression, viewable| Count["Countdown<br/>(game paused)"]
  Count -->|click| Click["Advertiser page opens"]
  Count -->|countdown ends: complete| Done["Close button enabled<br/>rewarded: Reward earned"]
  Count -->|skip, rewarded only| Close
  Done --> Close["Ad closed: close event"]
  Close -->|rewarded and completed| Grant["Reward claimed<br/>and given to the game"]
```

| Format | Behaviour |
| --- | --- |
| **Rewarded** | Opt-in. A countdown with a progress bar; *Skip* forfeits the reward. On completion the server grants the reward and the game is told after the ad closes |
| **Interstitial** | Shown at a natural pause. *Close* unlocks after a few seconds. The server sets a minimum interval (20 s in development, 90 s in production) |
| **Banner** | Rendered inside a `RectTransform` the game owns, so the game controls layout. Rotates every 30 s; counts impressions only while visible |

### Rewarded flow end to end

```mermaid
sequenceDiagram
  actor P as Player
  participant G as Game
  participant S as SDK
  participant A as API
  participant GS as Game server
  G->>S: ShowRewarded()
  S->>A: events: impression, viewable
  Note over S: countdown finishes
  S->>S: claim queued (saved to disk)
  P->>S: closes the ad
  S->>A: events: complete, close
  S->>A: POST /v1/rewards/claim
  A-->>S: grant
  A->>GS: signed postback
  S-->>G: OnRewardGrantRequested(grant)
  G->>G: credit once per grant id, save
  G->>S: AcknowledgeGrant(id)
  S->>A: POST /v1/rewards/ack
```

Rewards are delivered **at least once**: if the game crashes before acknowledging, the grant comes back on the next launch. The game de-duplicates by grant id. The [architecture doc](docs/architecture.md#rewarded-ad) has a table of what happens if the game crashes between any two steps.

---

## Implement it in your game

**1. Run the API** (Node 22):

```bash
cd api && npm install && npm run start:dev    # http://localhost:3000, demo app key: app_dogpark_dev
```

**2. Install the package.** *Window > Package Manager > + > Add package from git URL…*

```
https://github.com/marcusvieira88/game-sdk.git?path=/unity/com.marcusvieira88.gamesdk#v0.1.0
```

**3. Configure.** *Tools > Game SDK > Settings*: create the settings asset, set the app key, click **Test connection**. For a local `http://` API, allow HTTP in *Player Settings > Allow downloads over HTTP* (the window offers a one-click fix).

**4. Initialize once and handle rewards:**

```csharp
using Marcusvieira88.GameAds;

public class Ads : MonoBehaviour
{
    void Awake()
    {
        GameSdk.OnRewardGrantRequested += grant =>
        {
            if (save.CreditOnce(grant.Id, grant.RewardType, grant.Amount))  // de-duplicate by grant id
                save.WriteToDisk();                                          // persist BEFORE acknowledging
            GameSdk.AcknowledgeGrant(grant.Id);
        };
        GameSdk.OnAdShown  += ad => { if (ad.Placement != AdPlacement.Banner) Time.timeScale = 0; };
        GameSdk.OnAdClosed += ad => Time.timeScale = 1;

        GameSdk.Initialize(new GameSdkConfig { AppKey = "app_dogpark_dev", ConsentGiven = player.Consented });
    }
}
```

**5. Show ads:**

```csharp
watchButton.gameObject.SetActive(GameSdk.IsAdReady(AdPlacement.Rewarded));
watchButton.onClick.AddListener(() => GameSdk.ShowRewarded("double_points"));

if (GameSdk.IsAdReady(AdPlacement.Interstitial)) GameSdk.ShowInterstitial();   // at a natural pause

GameSdk.ShowBanner(bannerSlot);   // a RectTransform in your canvas
```

`Initialize` never blocks or throws. If the API is down the game keeps working, and the SDK reconnects in the background.

- [Integration guide](unity/com.marcusvieira88.gamesdk/Documentation~/integration-guide.md): full walkthrough, troubleshooting, privacy.
- [API reference](unity/com.marcusvieira88.gamesdk/Documentation~/api-reference.md): every public type, method and event.
- Sample scene: *Package Manager > Game SDK > Samples > Basic Integration*.
- A real integration: Pawfect Park's [AdsBridge.cs](https://github.com/marcusvieira88/unity-dog-game/blob/main/Assets/_Game/Scripts/Ads/AdsBridge.cs).

---

## Tests

| Where | What |
| --- | --- |
| `api`: `npm test`, `npm run test:e2e` | Unit tests, plus the full HTTP flow against an in-memory database (runs in GitHub Actions) |
| SDK: EditMode (40 tests) | Every flow against a fake API and clock: offline start, expired session, crash before claim, lost ack, caps, expiry, banners |
| SDK: PlayMode | A real rewarded ad, end to end, against the local API |

## More

- [docs/architecture.md](docs/architecture.md): diagrams of init, rewarded and tracking flows, and crash recovery.
- [docs/sdk-design-notes.md](docs/sdk-design-notes.md): what building an SDK from scratch teaches you.
- [api/README.md](api/README.md): endpoints, error codes, postback signatures.
- [PLAN.md](PLAN.md): the original plan and milestones.
