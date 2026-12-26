# Building an SDK from scratch: design notes

What turned out to matter while building this, roughly in order of how much it shaped the code.

## 1. The host's app is not yours

An SDK runs inside someone else's game, so the first rule is to do no harm.

* **Never throw into the host.** Every public method is wrapped in `try/catch` (`GameSdk.Run`). Internal failures become `OnError` plus a log line. A crash in the ads SDK is a crash in their game.
* **Never block.** `Initialize` returns immediately; everything else is asynchronous. When the server is down, the game plays normally and the SDK retries quietly (one warning, then verbose logs).
* **Don't touch shared state.** The SDK has its own canvas, its own folder in `persistentDataPath`, and it never changes `Time.timeScale` or the host's scenes. Pausing during ads is opt-in (`PauseAudioDuringAds`), and the game decides via `OnAdShown`/`OnAdClosed`. In Pawfect Park the bridge sets `timeScale = 0`.
* **Zero dependencies.** A popular JSON library at the wrong version in your package can break a game's build. The SDK ships a ~250-line JSON reader/writer instead, and builds its UI in code, so there are no prefabs, fonts or sprites to import.
* **Survive Unity quirks.** Statics are reset in `RuntimeInitializeOnLoadMethod(SubsystemRegistration)`, so "Enter Play Mode without domain reload" doesn't leak state between sessions.

## 2. A small public surface

One static class, a config object, a few immutable info types and events. Everything else is `internal`, exposed to tests with `InternalsVisibleTo`. Each public member is a promise you have to keep across versions, so start small: it's easy to add API and painful to remove it.

Events are queued and raised on the next frame (`MainThreadDispatcher`). Host handlers therefore never run in the middle of an SDK operation (no re-entrancy surprises), always run on the main thread, and an exception in a handler is caught and logged.

## 3. Make the core testable without Unity

`SdkCore` is plain C#, driven by `Tick()`, with network (`ITransport`), disk (`IStorage`), time (`IClock`) and rendering (`IAdPresenter`) injected. The unit tests wire it to a `FakeApi` that imitates the real server's rules, then run whole scenarios in milliseconds:

* offline at launch, then recovering
* session expiring mid-request
* the app killed between "ad completed" and "reward claimed"
* an acknowledgement lost on the network

A fake clock is what makes backoff, frequency caps, banner rotation and ad expiry testable at all. One PlayMode test then runs the real stack against the local API, to catch what fakes can't: HTTP settings, real UI, real files.

## 4. Money needs at-least-once delivery plus idempotency

Rewards are where "usually works" is not good enough. The design:

* **The server is the source of truth.** A grant only exists after the server has seen the `complete` event. The client can't just decide it earned something.
* **Every step is idempotent.** Events have client ids, claiming the same impression returns the same grant, and acks can repeat.
* **Every pending step is persisted.** Claims and acks are queued to disk, and `/rewards/pending` re-delivers anything not acknowledged.
* **The game de-duplicates.** By grant id, and it saves *before* acknowledging. This is the one rule the integration guide repeats.

The alternative, exactly-once delivery, isn't achievable over an unreliable network. At-least-once with idempotent consumers is.

## 5. Remote control

`/v1/init` returns config: a kill switch, per-placement switches and intervals, and polling and batching timings. Combined with `X-Sdk-Version` and a server-side `minSdkVersion` (`426 Upgrade Required`), operators can react to a bad campaign or a buggy SDK version without waiting for players to update their games.

## 6. Network etiquette

* Back off on failures (init: 2 s to 60 s; ad loads: 5 s to 120 s; no-fill: 30 s pause). Never hammer a struggling server.
* Batch analytics (10 s or 20 events), and flush early only when it matters (before a claim, on pause, after a click).
* Treat 4xx as "don't retry" (except 401, which means "refresh the session", and 409, which means "not yet") and 5xx/network as "retry later".
* Refresh the session before it expires, so players don't hit 401s mid-ad.

## 7. Developer experience is part of the product

* A settings window with a **Test connection** button, and a warning (plus a one-click fix) when Unity would block plain HTTP.
* A build validator that warns about a missing key or the local environment in a release build.
* Log lines prefixed with `[GameSdk]`, and reasons that are machine-readable (`invalid_app_key`, `sdk_outdated`).
* A sample scene that is the integration guide in executable form.

## 8. Keep integration code on the game's side of a seam

Pawfect Park was built with integration hooks before the SDK existed (`IRewardSink`, `IAdPlacementHost`, `GameIntegration.Ready`). The ads bridge is a separate assembly that only uses those hooks: delete the folder and the game still builds. Two fixes ended up in the game, not the SDK:

* Interstitials wait until the "New friend!" popup is closed: that is the game's definition of a natural pause.
* The collection grid shrinks when the banner slot is visible.

Ad timing and layout are game decisions. The SDK provides mechanisms; the game provides policy.
