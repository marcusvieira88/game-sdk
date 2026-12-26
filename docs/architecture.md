# Architecture

```mermaid
flowchart LR
  subgraph Game["Unity game (e.g. Pawfect Park)"]
    Bridge["Game's ads bridge<br/>(its own assembly)"]
  end
  subgraph SDK["Unity package: Marcusvieira88.GameAds"]
    Facade["GameSdk<br/>static facade"]
    Core["SdkCore<br/>state machine + flows"]
    Cache["AdCache"]
    Queue["EventQueue"]
    Rewards["RewardManager"]
    Overlay["AdOverlay<br/>(uGUI built in code)"]
    Wall["OfferwallController"]
    Api["ApiClient"]
    Transport["ITransport<br/>(UnityWebRequest)"]
    Storage["IStorage<br/>(files)"]
  end
  subgraph Server["API (NestJS, localhost:3000)"]
    Init["/v1/init"]
    Ads["/v1/ads"]
    Events["/v1/events"]
    Rw["/v1/rewards/*"]
    Offers["/v1/offers/*"]
    PB["Postback worker"]
    DB[(SQLite)]
  end
  GameServer["Game server<br/>(dev: /dev/postback-sink)"]
  Advertiser["Advertiser server<br/>(dev: /store demo page)"]

  Bridge --> Facade --> Core
  Core --> Cache & Queue & Rewards & Overlay & Wall
  Wall --> Overlay
  Cache & Queue & Rewards & Wall --> Api --> Transport
  Queue & Rewards --> Storage
  Transport -- HTTPS/JSON --> Init & Ads & Events & Rw & Offers
  Init & Ads & Events & Rw & Offers --> DB
  Advertiser -- "HMAC-signed conversion" --> Offers
  Offers --> PB
  Rw --> PB -- "HMAC-signed POST" --> GameServer
```

**Layers inside the SDK**

| Layer | Knows about | Doesn't know about |
| --- | --- | --- |
| `GameSdk` (public) | Exceptions, Unity lifecycle, the static events | HTTP, JSON |
| `SdkCore` | Business rules: states, show flows, caps, banner rotation | Unity UI, UnityWebRequest |
| `AdCache`, `EventQueue`, `RewardManager`, `OfferwallController` | One concern each, with retry and backoff | Each other (Core wires them) |
| `ApiClient` | URLs, headers, auth refresh | What the responses mean |
| `ITransport`, `IStorage`, `IClock`, `IAdPresenter` | The outside world | Everything above |

Everything below the facade is plain C# driven by `Tick()`, so the whole SDK runs in EditMode tests with fakes. Unity-only behaviour (`MonoBehaviour`, coroutines, uGUI) lives at the edges: `SdkRunner`, `UnityWebRequestTransport` and `AdOverlay`.

## Init

```mermaid
sequenceDiagram
  participant G as Game
  participant S as SDK
  participant A as API
  G->>S: Initialize(config)
  S->>S: load install id, restore queued events and rewards
  S->>A: POST /v1/init (X-App-Key, installId, platform, sdkVersion, consent)
  alt 200
    A-->>S: sessionToken (1h) + remote config
    S-->>G: OnStatusChanged(Ready)
    S->>A: GET /v1/ads (interstitial, rewarded) — preload
  else network or 5xx
    S->>S: retry after 2, 4, 8 … 60 s (status stays Initializing)
  else 401 / 426 / enabled=false
    S-->>G: Error(invalid_app_key) / Disabled(sdk_outdated) / Disabled(reason)
  end
```

The session is refreshed 2 minutes before it expires, and again whenever a call returns 401. Concurrent callers wait on a single re-init.

## Rewarded ad

```mermaid
sequenceDiagram
  participant G as Game
  participant S as SDK
  participant A as API
  participant GS as Game server
  G->>S: ShowRewarded()
  S->>S: overlay + countdown, track impression and viewable
  S->>S: countdown ends: track complete, queue claim (persisted)
  G-->>S: player closes the ad
  S->>A: POST /v1/events (flush, so the server knows it completed)
  S->>A: POST /v1/rewards/claim {impressionId}
  A-->>S: grant (same grant if claimed twice)
  A->>GS: signed postback (retried with backoff)
  S-->>G: OnRewardGrantRequested(grant)
  G->>G: credit if new grant id, save
  G->>S: AcknowledgeGrant(id)
  S->>A: POST /v1/rewards/ack (queued and persisted until it succeeds)
```

What happens if the game dies between any two steps:

| Dies after… | Recovery on next launch |
| --- | --- |
| complete, before the claim | The claim queue is on disk, so it claims |
| claim, before the game credits | `GET /v1/rewards/pending` returns the grant; it is raised again |
| crediting, before the ack | Raised again; the game's grant-id check skips it and acks |
| ack queued, before it is sent | The ack queue is on disk; the grant is not raised again |

## Offer wall

```mermaid
stateDiagram-v2
  [*] --> Closed
  Closed --> Loading: ShowOfferwall()
  Loading --> Showing: offers + art downloaded
  Loading --> Error: request failed
  Loading --> Empty: no offers
  Error --> Loading: Try again
  Showing --> Starting: Play & earn
  Starting --> Showing: click recorded, store link opened
  Showing --> Showing: game regains focus (quiet refresh)
  Showing --> Closed: ×
  Error --> Closed: ×
  Empty --> Closed: ×
```

What each step tracks and changes:

| Step | Client | Server |
| --- | --- | --- |
| Open | `offerwall_open` custom event, game pauses on `OnOfferwallOpened` | `GET /v1/offers` reads the install's progress |
| Play & earn | `offer_click` event, flushed at once; card switches to *Continue playing* | `POST /v1/offers/:id/start` creates (or returns) the click id |
| Goal reached | nothing yet: the player is in the other game | The signed conversion creates a grant keyed `<clickId>:<goalId>` and queues a postback |
| Back in the game | `OnFocus` polls pending rewards and refreshes the wall | `GET /v1/rewards/pending` returns the new grant |
| Close | `offerwall_close` event, reward poll, game resumes on `OnOfferwallClosed` | — |

An offer reward is an ordinary grant, so it inherits everything in [Rewarded ad](#rewarded-ad): at-least-once delivery, the game's grant-id check, the persisted ack queue and the signed postback.

## Tracking

Events get a client-generated `eventId` and go into a persisted queue (max 500). The queue flushes 10 s after the first event, immediately at 20 events, before every claim, and on pause. Failed sends back off from 2 s up to 60 s. The server ignores ids it has already stored, so resending a batch is always safe.
