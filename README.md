# Game SDK

A from-scratch, learning-oriented **in-game ads SDK** for Unity and the **API** behind it.

The SDK shows banner, interstitial and rewarded ads inside a game, tracks impressions and clicks, and delivers rewards reliably to the player. The first game to use it is [Pawfect Park](https://github.com/marcusvieira88/unity-dog-game), a dog-petting game.

| Folder | What | Status |
| --- | --- | --- |
| [`api/`](api) | NestJS + TypeScript backend: sessions, ad serving, events, rewards, signed postbacks, admin dashboard | ✅ |
| `unity/com.marcusvieira88.gamesdk/` | Unity package (UPM) with no third-party dependencies | 🚧 next |

See [PLAN.md](PLAN.md) for the design and milestones.

## Quick start (API)

```bash
cd api && npm install && npm run start:dev
open http://localhost:3000/docs     # API reference
open http://localhost:3000/admin    # dashboard (admin / admin)
```

Everything runs on your own Mac: SQLite storage, and creatives rendered by the API itself on first boot.
