# Game SDK

A from-scratch, learning-oriented **in-game ads SDK** for Unity and the **API** behind it.

The SDK shows banner, interstitial and rewarded ads inside a game, tracks impressions and clicks, and delivers rewards reliably to the player. The first game to use it is [Pawfect Park](https://github.com/marcusvieira88/unity-dog-game), a dog-petting game.

| Folder | What | Status |
| --- | --- | --- |
| [`api/`](api) | NestJS + TypeScript backend: sessions, ad serving, events, rewards, signed postbacks, admin dashboard | ✅ |
| [`unity/com.marcusvieira88.gamesdk/`](unity/com.marcusvieira88.gamesdk) | Unity package (UPM): banner, interstitial and rewarded ads, tracking, rewards. No third-party dependencies | ✅ |
| [`unity/SdkSandbox/`](unity/SdkSandbox) | Unity project used to develop and test the package | ✅ |

See [PLAN.md](PLAN.md) for the design and milestones, [docs/architecture.md](docs/architecture.md) for diagrams and flows, [docs/sdk-design-notes.md](docs/sdk-design-notes.md) for the lessons learned, and the [integration guide](unity/com.marcusvieira88.gamesdk/Documentation~/integration-guide.md) to add ads to a game.

## Install in a game

```
https://github.com/marcusvieira88/game-sdk.git?path=/unity/com.marcusvieira88.gamesdk#v0.1.0
```

## Quick start (API)

```bash
cd api && npm install && npm run start:dev
open http://localhost:3000/docs     # API reference
open http://localhost:3000/admin    # dashboard (admin / admin)
```

Everything runs on your own Mac: SQLite storage, and creatives rendered by the API itself on first boot.
