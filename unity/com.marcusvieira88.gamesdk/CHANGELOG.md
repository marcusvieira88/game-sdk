# Changelog

This package follows [Semantic Versioning](https://semver.org). The server can require a minimum SDK version (`426 Upgrade Required`).

## [0.2.0] - 2026-12-26

### Added
- Offer wall: `GameSdk.ShowOfferwall(context)`, `IsOfferwallAvailable` and the `OnOfferwallOpened` / `OnOfferwallClosed` / `OnOfferwallFailed` events.
- A full-page view with up to 3 game offers: art, studio, total reward, goals with their rewards, progress for started offers, and loading, empty and error states with *Try again*.
- Offer rewards are ordinary grants, raised through `OnRewardGrantRequested`.
- On app focus the SDK polls pending rewards and refreshes an open offer wall.
- Remote config `offerwall.enabled` lets the server switch the offer wall off.

### Changed
- The rewarded ad's reward label grows to fit longer reward names instead of being cut off.

### Server (API)
- Frequency caps are counted per campaign *and format*, so banner rotation can no longer use up the cap of rewarded and interstitial ads.
- New endpoints: `GET /v1/offers`, `POST /v1/offers/:id/start`, `POST /v1/offers/conversions` (HMAC-signed), and a demo store page.

## [0.1.0] - 2026-12-26

### Added
- `GameSdk` facade: `Initialize`, `IsAdReady`, `LoadAd`, `ShowBanner`/`HideBanner`, `ShowInterstitial`, `ShowRewarded`, `TrackEvent`, `AcknowledgeGrant`, `Shutdown`.
- Events raised on the main thread: status, ad loaded/shown/clicked/closed/failed, reward grant, error, log.
- Session init with remote config (kill switch, per-placement intervals, polling and flush timings) and background retry with exponential backoff.
- Automatic preloading, a one-ad cache per placement, no-fill pause, and expiry handling.
- Code-built overlay UI: rewarded countdown with skip and progress bar, interstitial close countdown, banners rendered into a game-provided RectTransform with rotation.
- Batched, idempotent event tracking persisted to disk (survives offline sessions and crashes).
- At-least-once reward delivery: persisted claim and ack queues, pending-grant polling, per-session de-duplication.
- `Tools > Game SDK > Settings` window with a connection test, and a build validator.
- EditMode unit tests (fake transport and API) and a PlayMode end-to-end test against the local API.
