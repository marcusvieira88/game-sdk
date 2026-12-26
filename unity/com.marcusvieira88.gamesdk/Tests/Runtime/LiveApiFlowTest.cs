using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Marcusvieira88.GameAds.PlayTests
{
    /// <summary>
    /// End-to-end against the real API on localhost:3000 (start it with `npm run start:dev`). Skipped when the API
    /// is not running. Exercises the real UnityWebRequest transport, overlay UI and file storage.
    /// </summary>
    [Category("Integration")]
    public class LiveApiFlowTest
    {
        private const string BaseUrl = "http://localhost:3000";
        private string storageDir;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            using (var probe = UnityWebRequest.Get(BaseUrl + "/health"))
            {
                probe.timeout = 3;
                yield return probe.SendWebRequest();
                if (probe.result != UnityWebRequest.Result.Success) Assert.Ignore("API not running on " + BaseUrl);
            }
            storageDir = Path.Combine(Application.temporaryCachePath, "GameSdkTest-" + Guid.NewGuid().ToString("N"));
            GameSdk.StorageDirectoryOverride = storageDir;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameSdk.Shutdown();
            GameSdk.StorageDirectoryOverride = null;
            yield return null;
            if (storageDir != null && Directory.Exists(storageDir)) Directory.Delete(storageDir, true);
        }

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator RewardedAdIsWatchedClaimedCreditedAndAcknowledged()
        {
            var grants = new List<RewardGrant>();
            var closed = 0;
            GameSdk.OnRewardGrantRequested += grants.Add;
            GameSdk.OnAdClosed += _ => closed++;

            GameSdk.Initialize(new GameSdkConfig
            {
                AppKey = "app_dogpark_dev",
                BaseUrl = BaseUrl,
                UserId = "playmode-test",
                ConsentGiven = true,
                LogLevel = SdkLogLevel.Warning,
            });

            yield return WaitUntil(() => GameSdk.Status.IsReady, 10, "SDK never became Ready: " + GameSdk.Status);
            yield return WaitUntil(() => GameSdk.IsAdReady(AdPlacement.Rewarded), 10, "rewarded ad never loaded");

            GameSdk.ShowRewarded("playmode_test");
            yield return null;
            var close = GameObject.Find("[GameSdk]/GameSdkOverlay/RewardedAd/Card/Media/Close")?.GetComponent<Button>();
            Assert.IsNotNull(close, "overlay was not built");

            // Seed rewarded creatives run 8 seconds; the close button only completes the ad after that.
            yield return new WaitForSecondsRealtime(8.5f);
            close.onClick.Invoke();

            yield return WaitUntil(() => grants.Count > 0, 15, "no reward was granted");
            Assert.AreEqual(1, closed);
            Assert.AreEqual(1, grants.Count);
            Assert.Greater(grants[0].Amount, 0);

            GameSdk.AcknowledgeGrant(grants[0].Id);
            yield return WaitUntil(() => GameSdk.Core.Rewards.PendingAcks == 0, 10, "ack was not delivered");
            Assert.AreEqual(1, grants.Count, "grant must not be raised twice");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float timeoutSec, string failure)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSec;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline) Assert.Fail(failure);
                yield return null;
            }
        }
    }
}
