# API reference

Namespace `Marcusvieira88.GameAds`. Everything else in the assembly is `internal`.

## `GameSdk` (static)

| Member | Description |
| --- | --- |
| `const string Version` | SDK version, also sent to the server on every request |
| `SdkStatus Status` | `NotInitialized`, `Initializing`, `Ready`, `Disabled(reason)` or `Error(reason)` |
| `bool IsInitialized` | `Initialize` has been called (and not `Shutdown`) |
| `void Initialize(GameSdkConfig config = null)` | Start the SDK. `null` reads `Resources/GameSdkSettings`. Calling it again is ignored |
| `bool IsAdReady(AdPlacement)` | An ad is downloaded and allowed for this placement |
| `void LoadAd(AdPlacement)` | Start loading in the background (interstitial and rewarded preload automatically) |
| `void ShowInterstitial()` | Full-screen ad, closable after its countdown. Subject to the server's interval |
| `void ShowRewarded(string rewardContext = null)` | Full-screen opt-in ad. Watching to the end leads to `OnRewardGrantRequested` |
| `void ShowBanner(RectTransform slot)` | Render banners into `slot`, rotating them. Stops when the slot is destroyed |
| `void HideBanner()` | Remove the banner |
| `bool IsOfferwallAvailable` | The SDK is ready and the server has the offer wall switched on |
| `void ShowOfferwall(string context = null)` | Full-page list of up to 3 games to try. `context` (where it was opened) is tracked. Goals the player reaches arrive as `OnRewardGrantRequested` |
| `void TrackEvent(string name, IDictionary<string, object> props = null)` | Custom analytics event (batched) |
| `void AcknowledgeGrant(string grantId)` | The game credited this grant; stop re-delivering it |
| `void Shutdown()` | Stop and destroy SDK objects. State on disk is kept |

### Events

All are raised on the main thread, on the frame after the change.

| Event | When |
| --- | --- |
| `OnStatusChanged(SdkStatus)` | Lifecycle transitions |
| `OnAdLoaded(AdInfo)` | An ad finished downloading |
| `OnAdShown(AdInfo)` | An ad became visible (pause the game here) |
| `OnAdClicked(AdInfo)` | The player opened the advertiser page |
| `OnAdClosed(AdInfo)` | A full-screen ad was dismissed (resume the game here) |
| `OnAdFailed(AdPlacement, SdkError)` | Load or show failed, including no fill and frequency caps |
| `OnOfferwallOpened` | The offer wall is on screen (pause the game here) |
| `OnOfferwallClosed` | The player closed the offer wall (resume the game here) |
| `OnOfferwallFailed(SdkError)` | The wall could not open: `NotReady`, `PlacementDisabled` (switched off by the server) or `AlreadyShowing` |
| `OnRewardGrantRequested(RewardGrant)` | Credit the player, then call `AcknowledgeGrant`. May repeat: de-duplicate by `Id` |
| `OnError(SdkError)` | Configuration, auth or connectivity problems |
| `OnLog(SdkLogLevel, string)` | Every log line at or above `LogLevel` |

## `GameSdkConfig`

| Field | Default | |
| --- | --- | --- |
| `AppKey` | (none) | Required |
| `UserId` | `null` | Your player id, forwarded in reward postbacks. No PII |
| `Environment` | `Development` | `Development` or `Production` |
| `BaseUrl` | `null` | Defaults to `http://localhost:3000` in Development; required in Production |
| `LogLevel` | `Info` | `Verbose`, `Info`, `Warning`, `Error` or `None` |
| `ConsentGiven` | `false` | Pass the player's choice; it is stored with the install so the server can restrict targeting |
| `AutoPreload` | `true` | Keep an interstitial and a rewarded ad ready |
| `PauseAudioDuringAds` | `false` | Pause `AudioListener` while a full-screen ad shows |
| `static FromSettings()` | | Build from the settings asset |

## Types

* `AdPlacement`: `Banner`, `Interstitial`, `Rewarded`
* `AdInfo`: `Placement`, `AdId`, `ImpressionId`, `CampaignId`, `Advertiser`, `Title`, `Reward` (rewarded only)
* `RewardInfo`: `Type`, `Amount`, `Label`
* `RewardGrant`: `Id`, `ImpressionId`, `RewardType`, `Amount`, `Label`, `CreatedAtUtc`
* `SdkError`: `Code` (`SdkErrorCode`), `Message`, `HttpStatus`
* `SdkErrorCode`: `NotInitialized`, `NotReady`, `NoFill`, `AlreadyShowing`, `FrequencyCapped`, `PlacementDisabled`, `InvalidArgument`, `InvalidConfig`, `Network`, `Server`, `Unauthorized`, `Disabled`, `Internal`
