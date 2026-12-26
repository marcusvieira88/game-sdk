using System.Linq;
using Marcusvieira88.GameAds.Internal;
using NUnit.Framework;
using UnityEngine;

namespace Marcusvieira88.GameAds.Tests
{
    public class InitTests
    {
        [Test]
        public void ReachesReadyAndPreloadsFullscreenAds()
        {
            var h = new Harness().Start();
            Assert.AreEqual(SdkState.Initializing, h.State);
            h.Step();

            Assert.AreEqual(SdkState.Ready, h.State);
            Assert.IsTrue(h.Core.IsAdReady(AdPlacement.Interstitial));
            Assert.IsTrue(h.Core.IsAdReady(AdPlacement.Rewarded));
            Assert.IsFalse(h.Core.IsAdReady(AdPlacement.Banner), "banners load only once a slot is provided");

            var init = h.Transport.Requests.First();
            Assert.AreEqual("app_test", init.Headers["X-App-Key"]);
            StringAssert.Contains("\"platform\":\"editor\"", init.Body);
            StringAssert.Contains("\"sdkVersion\":\"" + SdkCore.Version + "\"", init.Body);
            StringAssert.Contains("\"consent\":true", init.Body);
            CollectionAssert.AreEqual(new[] { SdkState.Initializing, SdkState.Ready }, h.Statuses.Select(s => s.State));
        }

        [Test]
        public void KeepsTheSameInstallIdAcrossLaunches()
        {
            var storage = new MemoryStorage();
            var first = new Harness(storage).StartReady().Core.InstallId;
            var second = new Harness(storage).StartReady().Core.InstallId;
            Assert.AreEqual(first, second);
            Assert.AreEqual(32, first.Length);
        }

        [Test]
        public void MissingAppKeyIsAConfigError()
        {
            var h = new Harness().Start(c => c.AppKey = " ");
            h.Step(60);
            Assert.AreEqual(SdkState.Error, h.State);
            Assert.AreEqual("missing_app_key", h.Core.Status.Reason);
            Assert.AreEqual(0, h.Transport.Requests.Count);
        }

        [Test]
        public void InvalidAppKeyStopsWithoutRetrying()
        {
            var h = new Harness();
            h.Server.InitStatus = 401;
            h.Start().Step().Step(300);
            Assert.AreEqual(SdkState.Error, h.State);
            Assert.AreEqual("invalid_app_key", h.Core.Status.Reason);
            Assert.AreEqual(1, h.Transport.Count("/v1/init"));
            Assert.AreEqual(SdkErrorCode.Unauthorized, h.Errors.Single().Code);
        }

        [Test]
        public void RetriesWithBackoffWhileOfflineThenRecovers()
        {
            var h = new Harness();
            h.Server.InitStatus = 0;
            h.Start().Step();
            Assert.AreEqual(SdkState.Initializing, h.State);
            Assert.AreEqual(1, h.Transport.Count("/v1/init"));

            h.Step(1.5);
            Assert.AreEqual(1, h.Transport.Count("/v1/init"), "first retry waits 2s");
            h.Step(1);
            Assert.AreEqual(2, h.Transport.Count("/v1/init"));
            h.Step(3);
            Assert.AreEqual(2, h.Transport.Count("/v1/init"), "second retry waits 4s");
            Assert.AreEqual(1, h.Errors.Count, "only the first failure is reported");

            h.Server.InitStatus = 200;
            h.Step(2);
            Assert.AreEqual(SdkState.Ready, h.State);
        }

        [Test]
        public void OutdatedSdkIsDisabledPermanently()
        {
            var h = new Harness();
            h.Server.InitStatus = 426;
            h.Start().Step().Step(1000);
            Assert.AreEqual(SdkState.Disabled, h.State);
            Assert.AreEqual("sdk_outdated", h.Core.Status.Reason);
            Assert.AreEqual(1, h.Transport.Count("/v1/init"));
        }

        [Test]
        public void RemoteKillSwitchDisablesAdsAndIsRecheckedLater()
        {
            var h = new Harness();
            h.Server.Enabled = false;
            h.Start().Step();
            Assert.AreEqual(SdkState.Disabled, h.State);
            Assert.AreEqual("maintenance", h.Core.Status.Reason);
            Assert.IsFalse(h.Core.IsAdReady(AdPlacement.Rewarded));

            h.Core.ShowFullscreen(AdPlacement.Rewarded, null);
            h.Step();
            Assert.AreEqual(SdkErrorCode.Disabled, h.Failures.Last().error.Code);

            h.Server.Enabled = true;
            h.Step(301);
            Assert.AreEqual(SdkState.Ready, h.State);
        }

        [Test]
        public void ExpiredSessionIsRefreshedTransparently()
        {
            var h = new Harness().StartReady();
            h.Server.ExpireSessions();
            h.Core.TrackEvent("level_up", null);
            h.Core.Events.FlushNow();
            h.Step();

            Assert.AreEqual(2, h.Transport.Count("/v1/init"));
            Assert.IsTrue(h.Server.Events.Any(e => e.Str("name") == "level_up"));
            Assert.AreEqual(SdkState.Ready, h.State);
        }

        [Test]
        public void SessionIsRenewedBeforeItExpires()
        {
            var h = new Harness().StartReady();
            h.Step(3600 - 200);
            Assert.AreEqual(1, h.Transport.Count("/v1/init"));
            h.Step(100);
            Assert.AreEqual(2, h.Transport.Count("/v1/init"));
        }
    }

    public class AdTests
    {
        [Test]
        public void InterstitialLifecycleTracksEventsAndPreloadsTheNext()
        {
            var h = new Harness().StartReady();
            h.Core.ShowFullscreen(AdPlacement.Interstitial, null);
            var imp = h.Presenter.FullscreenAd.Data.ImpressionId;
            Assert.IsTrue(h.Presenter.IsShowingFullscreen);
            Assert.IsFalse(h.Core.IsAdReady(AdPlacement.Interstitial));

            h.Presenter.Complete();
            h.Presenter.Close();
            h.Core.Events.FlushNow();
            h.Step();

            CollectionAssert.AreEqual(new[] { "impression", "viewable", "complete", "close" }, h.Server.EventTypesFor(imp));
            Assert.AreEqual(1, h.Shown.Count);
            Assert.AreEqual(1, h.Closed.Count);
            Assert.IsTrue(h.Core.IsAdReady(AdPlacement.Interstitial), "next one preloaded");
        }

        [Test]
        public void InterstitialRespectsTheFrequencyCap()
        {
            var h = new Harness().StartReady();
            h.Core.ShowFullscreen(AdPlacement.Interstitial, null);
            h.Presenter.Close();
            h.Step();

            h.Core.ShowFullscreen(AdPlacement.Interstitial, null);
            h.Step();
            Assert.AreEqual(SdkErrorCode.FrequencyCapped, h.Failures.Last().error.Code);
            Assert.IsFalse(h.Presenter.IsShowingFullscreen);

            h.Step(21);
            h.Core.ShowFullscreen(AdPlacement.Interstitial, null);
            Assert.IsTrue(h.Presenter.IsShowingFullscreen);
        }

        [Test]
        public void ShowingBeforeReadyOrTwiceFailsGracefully()
        {
            var h = new Harness().Start();
            h.Core.ShowFullscreen(AdPlacement.Rewarded, null);
            h.Step();
            Assert.AreEqual(SdkErrorCode.NotReady, h.Failures.Last().error.Code);

            h.Core.ShowFullscreen(AdPlacement.Rewarded, null);
            h.Core.ShowFullscreen(AdPlacement.Interstitial, null);
            h.Step();
            Assert.AreEqual(SdkErrorCode.AlreadyShowing, h.Failures.Last().error.Code);

            h.Core.ShowFullscreen(AdPlacement.Banner, null);
            h.Step();
            Assert.AreEqual(SdkErrorCode.InvalidArgument, h.Failures.Last().error.Code);
        }

        [Test]
        public void ClickTracksAndOpensTheAdvertiserUrl()
        {
            var h = new Harness().StartReady();
            h.Core.ShowFullscreen(AdPlacement.Interstitial, null);
            var imp = h.Presenter.FullscreenAd.Data.ImpressionId;
            h.Presenter.Click();
            h.Step();
            CollectionAssert.AreEqual(new[] { "https://example.com/test" }, h.OpenedUrls);
            Assert.AreEqual(1, h.Clicked.Count);
            CollectionAssert.Contains(h.Server.EventTypesFor(imp).ToList(), "click");
        }

        [Test]
        public void NoFillWaitsBeforeAskingAgain()
        {
            var h = new Harness();
            h.Server.AdStatus = 204;
            h.StartReady();
            Assert.IsTrue(h.Failures.Any(f => f.error.Code == SdkErrorCode.NoFill));
            var requests = h.Transport.Count("/v1/ads");

            h.Step(20);
            Assert.AreEqual(requests, h.Transport.Count("/v1/ads"));
            h.Server.AdStatus = 200;
            h.Step(11);
            Assert.IsTrue(h.Core.IsAdReady(AdPlacement.Rewarded));
        }

        [Test]
        public void CreativeDownloadFailureBacksOff()
        {
            var h = new Harness();
            h.Transport.FailImages = true;
            h.StartReady();
            Assert.IsFalse(h.Core.IsAdReady(AdPlacement.Rewarded));
            Assert.IsTrue(h.Failures.Any(f => f.error.Code == SdkErrorCode.Network));

            h.Transport.FailImages = false;
            h.Step(6);
            Assert.IsTrue(h.Core.IsAdReady(AdPlacement.Rewarded));
        }

        [Test]
        public void ExpiredAdsAreNeverShown()
        {
            var h = new Harness();
            h.Server.AdTtlSec = 600;
            h.StartReady();
            var first = h.Transport.Count("/v1/ads");
            h.Step(560);
            Assert.Greater(h.Transport.Count("/v1/ads"), first, "expired ads are replaced");
            Assert.IsTrue(h.Core.IsAdReady(AdPlacement.Rewarded));
        }

        [Test]
        public void BannerRendersInSlotRotatesAndCleansUp()
        {
            var h = new Harness().StartReady();
            var go = new GameObject("slot", typeof(RectTransform));
            try
            {
                h.Core.ShowBanner((RectTransform)go.transform);
                h.Step();
                Assert.AreEqual(1, h.Presenter.BannersShown);

                h.Step(31);
                Assert.AreEqual(2, h.Presenter.BannersShown, "rotates after the refresh interval");

                go.SetActive(false);
                h.Step(31);
                Assert.AreEqual(2, h.Presenter.BannersShown, "no impressions while the slot is hidden");

                go.SetActive(true);
                h.Core.HideBanner();
                h.Step(31);
                Assert.IsNull(h.Presenter.Banner);
                Assert.AreEqual(2, h.Presenter.BannersShown);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void DestroyedBannerSlotStopsTheBanner()
        {
            var h = new Harness().StartReady();
            var go = new GameObject("slot", typeof(RectTransform));
            h.Core.ShowBanner((RectTransform)go.transform);
            h.Step();
            Object.DestroyImmediate(go);
            h.Step(31);
            Assert.IsNull(h.Presenter.Banner);
            Assert.AreEqual(1, h.Presenter.BannersShown);
        }
    }

    public class EventQueueTests
    {
        [Test]
        public void BatchesBySizeOrInterval()
        {
            var h = new Harness().StartReady();
            h.Core.TrackEvent("a", null);
            h.Step(1);
            Assert.AreEqual(0, h.Server.Events.Count, "waits for the flush interval");
            h.Step(10);
            Assert.AreEqual(1, h.Server.Events.Count);

            for (var i = 0; i < 20; i++) h.Core.TrackEvent("bulk", null);
            h.Step(0.1);
            Assert.AreEqual(21, h.Server.Events.Count, "a full batch goes out immediately");
        }

        [Test]
        public void CustomEventsCarryNameAndProps()
        {
            var h = new Harness().StartReady();
            h.Core.TrackEvent("level_up", new System.Collections.Generic.Dictionary<string, object> { ["level"] = 3, ["mode"] = "hard" });
            h.Step(11);
            var e = h.Server.Events.Single();
            Assert.AreEqual("custom", e.Str("type"));
            Assert.AreEqual("level_up", e.Str("name"));
            Assert.AreEqual(3, e.Obj("props").Int("level"));
            Assert.AreEqual("hard", e.Obj("props").Str("mode"));
        }

        [Test]
        public void SurvivesOfflineAndRestartWithoutDuplicates()
        {
            var storage = new MemoryStorage();
            var a = new Harness(storage).StartReady();
            a.Server.EventsStatus = 503;
            a.Core.TrackEvent("one", null);
            a.Core.TrackEvent("two", null);
            a.Step(11);
            Assert.AreEqual(0, a.Server.Events.Count);
            StringAssert.Contains("\"one\"", storage.Read("events"));

            // Next launch: same storage, server healthy again.
            var b = new Harness(storage, a.Server, a.Clock);
            a.Server.EventsStatus = 200;
            b.StartReady().Step(11);
            CollectionAssert.AreEqual(new[] { "one", "two" }, b.Server.Events.Select(e => e.Str("name")));
            Assert.AreEqual(0, b.Core.Events.Count);
        }

        [Test]
        public void QueueIsBounded()
        {
            var h = new Harness().Start();
            for (var i = 0; i < EventQueue.MaxQueued + 50; i++) h.Core.TrackEvent("e" + i, null);
            Assert.AreEqual(EventQueue.MaxQueued, h.Core.Events.Count);
        }
    }

    public class RewardTests
    {
        [Test]
        public void CompletedRewardedAdGrantsOnceAfterTheAdCloses()
        {
            var h = new Harness().StartReady();
            h.Core.ShowFullscreen(AdPlacement.Rewarded, "double_points");
            h.Presenter.Complete();
            h.Step(1);
            Assert.AreEqual(0, h.Grants.Count, "held back while the ad is still on screen");

            h.Presenter.Close();
            h.Step();
            var grant = h.Grants.Single();
            Assert.AreEqual("points", grant.RewardType);
            Assert.AreEqual(250, grant.Amount);

            h.Step(31); // a pending poll returns the same (unacknowledged) grant: not raised twice in one session
            Assert.AreEqual(1, h.Grants.Count);

            h.Core.AcknowledgeGrant(grant.Id);
            h.Step();
            CollectionAssert.Contains(h.Server.Acked, grant.Id);
            Assert.AreEqual(0, h.Core.Rewards.PendingAcks);
        }

        [Test]
        public void SkippingTheAdEarnsNothing()
        {
            var h = new Harness().StartReady();
            h.Core.ShowFullscreen(AdPlacement.Rewarded, null);
            var imp = h.Presenter.FullscreenAd.Data.ImpressionId;
            h.Presenter.Close();
            h.Step(60);
            Assert.AreEqual(0, h.Grants.Count);
            Assert.AreEqual(0, h.Transport.Count("/v1/rewards/claim"));
            Assert.AreEqual("false", h.Server.Events.Last(e => e.Str("impressionId") == imp && e.Str("type") == "close")
                .Obj("props")["completed"].ToString().ToLowerInvariant());
        }

        [Test]
        public void UnacknowledgedGrantIsRedeliveredAfterRestart()
        {
            var storage = new MemoryStorage();
            var a = new Harness(storage).StartReady();
            a.WatchRewardedToTheEnd();
            var grant = a.Grants.Single();
            // the game crashes before crediting/acknowledging

            var b = new Harness(storage, a.Server, a.Clock).StartReady();
            b.Step();
            Assert.AreEqual(grant.Id, b.Grants.Single().Id);
            b.Core.AcknowledgeGrant(grant.Id);
            b.Step();

            var c = new Harness(storage, a.Server, a.Clock).StartReady();
            c.Step(31);
            Assert.AreEqual(0, c.Grants.Count, "acknowledged grants never come back");
        }

        [Test]
        public void LostAckIsRetriedAndTheGrantIsNotRaisedAgain()
        {
            var storage = new MemoryStorage();
            var a = new Harness(storage).StartReady();
            a.WatchRewardedToTheEnd();
            var grant = a.Grants.Single();
            a.Server.AckStatus = 500;
            a.Core.AcknowledgeGrant(grant.Id);
            a.Step();
            Assert.AreEqual(1, a.Core.Rewards.PendingAcks);

            a.Server.AckStatus = 200;
            var b = new Harness(storage, a.Server, a.Clock).StartReady();
            b.Step();
            Assert.AreEqual(0, b.Grants.Count, "already credited before the restart");
            CollectionAssert.Contains(b.Server.Acked, grant.Id);
        }

        [Test]
        public void ClaimSurvivesACrashBeforeTheAdIsClosed()
        {
            var storage = new MemoryStorage();
            var a = new Harness(storage).StartReady();
            a.Server.EventsStatus = 503; // offline at the moment of completion
            a.Core.ShowFullscreen(AdPlacement.Rewarded, null);
            a.Presenter.Complete();
            a.Step();
            Assert.AreEqual(0, a.Grants.Count);
            // crash: the ad never closes

            a.Server.EventsStatus = 200;
            var b = new Harness(storage, a.Server, a.Clock).StartReady();
            b.Step(5);
            Assert.AreEqual(1, b.Grants.Count);
        }

        [Test]
        public void ClaimRetriesWhileTheServerHasNotSeenCompletion()
        {
            var h = new Harness().StartReady();
            h.Server.EventsStatus = 503;
            h.Core.ShowFullscreen(AdPlacement.Rewarded, null);
            h.Presenter.Complete();
            h.Presenter.Close();
            h.Step(1);
            Assert.AreEqual(0, h.Grants.Count);
            Assert.AreEqual(1, h.Core.Rewards.PendingClaims);

            h.Server.EventsStatus = 200;
            h.Step(30, 30);
            Assert.AreEqual(1, h.Grants.Count);
            Assert.AreEqual(0, h.Core.Rewards.PendingClaims);
        }
    }

    public class FrequencyCapperTests
    {
        [Test]
        public void EnforcesMinimumInterval()
        {
            var caps = new FrequencyCapper();
            Assert.IsTrue(caps.CanShow(AdPlacement.Interstitial, 30, 0));
            caps.MarkShown(AdPlacement.Interstitial, 10);
            Assert.IsFalse(caps.CanShow(AdPlacement.Interstitial, 30, 39));
            Assert.AreEqual(1, caps.SecondsUntilAllowed(AdPlacement.Interstitial, 30, 39), 1e-9);
            Assert.IsTrue(caps.CanShow(AdPlacement.Interstitial, 30, 40));
            Assert.IsTrue(caps.CanShow(AdPlacement.Rewarded, 30, 11), "placements are independent");
        }
    }
}
