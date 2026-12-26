# Integration guide

About ten minutes from an empty project to a rewarded ad.

## 1. Run the API

The SDK needs its backend. Locally:

```bash
cd api && npm install && npm run start:dev    # http://localhost:3000
```

The API seeds a demo app with the key **`app_dogpark_dev`**.

## 2. Install the package

*Window > Package Manager > + > Add package from git URL…*

```
https://github.com/marcusvieira88/game-sdk.git?path=/unity/com.marcusvieira88.gamesdk#v0.2.0
```

To work on the SDK itself, use a local path instead: `"com.marcusvieira88.gamesdk": "file:../path/to/unity/com.marcusvieira88.gamesdk"` in `Packages/manifest.json`.

## 3. Configure

Open **Tools > Game SDK > Settings**, click **Create settings asset** and set:

| Field | Value |
| --- | --- |
| Environment | Development |
| Development app key | `app_dogpark_dev` |
| Development API URL | `http://localhost:3000` |

Click **Test connection**. Unity blocks plain HTTP by default; the window offers **Allow HTTP in development builds** (*Player Settings > Allow downloads over HTTP*). Production servers should use HTTPS.

The asset lives in `Assets/Resources/GameSdkSettings.asset`. You can skip it entirely and pass a `GameSdkConfig` in code.

## 4. Initialize once

```csharp
using Marcusvieira88.GameAds;

public class AdsBootstrap : MonoBehaviour
{
    void Awake()
    {
        GameSdk.OnRewardGrantRequested += OnReward;           // subscribe first
        GameSdk.OnStatusChanged += s => Debug.Log("Ads: " + s);

        var config = GameSdkConfig.FromSettings();             // or new GameSdkConfig { AppKey = ... }
        config.UserId = player.Id;                             // optional, never PII
        config.ConsentGiven = player.AcceptedAds;              // your consent flow decides
        GameSdk.Initialize(config);
    }
}
```

`Initialize` never throws and never blocks. If the server is down, the status stays `Initializing` and the SDK keeps retrying in the background (2 s, 4 s, 8 s and so on, up to 60 s). The game keeps working without ads.

## 5. Show ads

```csharp
// Rewarded: opt-in, so show the button only when an ad is ready.
watchButton.interactable = GameSdk.IsAdReady(AdPlacement.Rewarded);
watchButton.onClick.AddListener(() => GameSdk.ShowRewarded("double_points"));

// Interstitial: at natural breaks. The SDK enforces the server's minimum interval.
GameSdk.ShowInterstitial();

// Banner: give it a RectTransform in your own canvas; it is stretched to fill it and rotates every 30 s.
GameSdk.ShowBanner(bannerSlot);
GameSdk.HideBanner();
```

Full-screen ads use the SDK's own canvas (sort order 32000) and real time, so they work even if you pause with `Time.timeScale = 0`. Use `OnAdShown` and `OnAdClosed` to pause and resume your game. Banners only count impressions while their slot is active in the hierarchy.

### Offer wall

A full page with up to 3 games the player can try. Each game has goals (*install and open*, *finish level 10*, …), and each goal pays a reward. Give it a button of its own:

```csharp
offersButton.gameObject.SetActive(GameSdk.IsOfferwallAvailable);
offersButton.onClick.AddListener(() => GameSdk.ShowOfferwall("main_menu"));

GameSdk.OnOfferwallOpened += () => Time.timeScale = 0;
GameSdk.OnOfferwallClosed += () => Time.timeScale = 1;
```

**Play & earn** opens the game's store page in the browser. The advertiser reports each goal to the API, and the reward reaches the game through `OnRewardGrantRequested`, the same handler as rewarded ads. The SDK checks for new rewards, and refreshes the wall, whenever the game regains focus. With the local API, the demo store page has buttons that simulate each goal.

## 6. Credit rewards correctly

Rewards are **at least once**: the same grant can arrive again after a crash or a lost acknowledgement. Make crediting idempotent:

```csharp
void OnReward(RewardGrant grant)
{
    if (!save.CreditedGrantIds.Contains(grant.Id))
    {
        save.CreditedGrantIds.Add(grant.Id);
        save.Points += grant.Amount;          // or switch on grant.RewardType
        save.Write();                         // persist BEFORE acknowledging
    }
    GameSdk.AcknowledgeGrant(grant.Id);       // always ack, even duplicates
}
```

The grant is raised after the ad closes, so your reward feedback is visible. Offer wall rewards use the same grants, so this one handler covers them too. Your server can also receive the same grant as a signed postback; see the API README.

## 7. Check it works

* Console lines start with `[GameSdk]`. Set `LogLevel = Verbose` to see every request.
* The **Tools > Game SDK > Open API Dashboard** menu shows impressions, completions and grants as they happen.
* Import the **Basic Integration** sample for a working reference scene.

## Troubleshooting

| Symptom | Cause |
| --- | --- |
| Status `Error (missing_app_key)` | No settings asset and no `AppKey` in the config |
| Status `Error (invalid_app_key)` | The server doesn't know the key; check the API seed or the dashboard |
| Status stays `Initializing` | API not reachable, or HTTP blocked by Player Settings (see step 3) |
| Status `Disabled (sdk_outdated)` | The server requires a newer SDK; update the package |
| `OnAdFailed` with `FrequencyCapped` | Interstitials shown faster than the server allows (20 s in dev, 90 s in prod) |
| `OnAdFailed` with `NoFill` | No campaign available right now; the SDK retries after 30 s |

## Privacy

The SDK sends: a random install id (created on first launch, not derived from the device), the optional `UserId` you pass, platform, SDK version, the consent flag, and ad interaction events. It does not read device identifiers, location or contacts. SDK state is stored in `Application.persistentDataPath/GameSdk/`.
