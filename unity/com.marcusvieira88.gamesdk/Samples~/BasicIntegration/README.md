# Basic Integration sample

`BasicIntegration.unity` contains a single GameObject with `BasicIntegrationDemo`, which builds its UI in code and shows the whole integration in about 40 lines:

1. Subscribe to the SDK events.
2. `GameSdk.Initialize(config)`.
3. Show an interstitial, a rewarded ad or a banner.
4. Credit rewards with de-duplication by grant id, then `GameSdk.AcknowledgeGrant`.

Start the API first (`cd api && npm run start:dev`), then press Play. Without a settings asset, the sample uses the demo app key `app_dogpark_dev`.
