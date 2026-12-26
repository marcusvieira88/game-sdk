# Changelog

This package follows [Semantic Versioning](https://semver.org). The server can require a minimum SDK version (`426 Upgrade Required`).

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
