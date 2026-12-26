# Game SDK for Unity

Banner, interstitial and rewarded ads for Unity games, with batched tracking and reliable reward delivery. Pure C#, with no third-party dependencies.

| Rewarded | Interstitial | Banner |
| --- | --- | --- |
| ![Rewarded](../../docs/images/rewarded.png) | ![Interstitial](../../docs/images/interstitial.png) | ![Banner](../../docs/images/collection_banner.png) |

```
https://github.com/marcusvieira88/game-sdk.git?path=/unity/com.marcusvieira88.gamesdk#v0.1.0
```

*Window > Package Manager > + > Add package from git URL…*

```csharp
using Marcusvieira88.GameAds;

GameSdk.OnRewardGrantRequested += grant =>
{
    if (wallet.CreditOnce(grant.Id, grant.Amount))   // de-duplicate by grant id
        Save();
    GameSdk.AcknowledgeGrant(grant.Id);
};
GameSdk.Initialize(new GameSdkConfig { AppKey = "app_dogpark_dev", ConsentGiven = true });

if (GameSdk.IsAdReady(AdPlacement.Rewarded)) GameSdk.ShowRewarded("double_points");
GameSdk.ShowBanner(myBannerSlotRectTransform);
GameSdk.ShowInterstitial();
```

* [Integration guide](Documentation~/integration-guide.md): a 10-minute setup
* [API reference](Documentation~/api-reference.md)
* Sample: *Package Manager > Game SDK > Samples > Basic Integration*
* [Changelog](CHANGELOG.md)

Requires Unity 6 and uGUI. Tested on macOS (editor and player).
