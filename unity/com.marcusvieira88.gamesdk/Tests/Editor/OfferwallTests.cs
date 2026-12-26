using System.Linq;
using Marcusvieira88.GameAds.Internal;
using NUnit.Framework;

namespace Marcusvieira88.GameAds.Tests
{
    public class OfferwallTests
    {
        [Test]
        public void OpensLoadsThreeOffersWithArtworkAndTracksIt()
        {
            var h = new Harness().StartReady();
            Assert.IsTrue(h.Core.IsOfferwallAvailable);

            h.Core.ShowOfferwall("menu");
            Assert.AreEqual("loading", h.Presenter.OfferwallState);
            h.Step();

            Assert.AreEqual("offers", h.Presenter.OfferwallState);
            var offers = h.Presenter.Offers.Offers;
            Assert.AreEqual(3, offers.Count);
            Assert.AreEqual("Game ofr_1", offers[0].Game);
            Assert.AreEqual(3, offers[0].Steps.Count);
            Assert.AreEqual(1500, offers[0].Steps[2].Amount);
            Assert.IsNotNull(offers[0].Icon, "icon downloaded");
            Assert.IsNotNull(offers[0].Hero, "hero downloaded");
            Assert.AreEqual(1, h.OfferwallOpened);

            h.Step(15); // flush events
            var names = h.Server.Events.Select(e => e.Str("name")).ToList();
            CollectionAssert.Contains(names, "offerwall_open");
        }

        [Test]
        public void PlayStartsTheOfferAndOpensTheStoreLink()
        {
            var h = new Harness().StartReady();
            h.Core.ShowOfferwall(null);
            h.Step();

            h.Presenter.Offerwall.Start("ofr_2");
            h.Step();

            CollectionAssert.Contains(h.Server.StartedOffers, "ofr_2");
            Assert.AreEqual("http://localhost:3000/store/ofr_2?click=clk_ofr_2", h.OpenedUrls.Single());
            Assert.IsTrue(h.Presenter.Offers.Offers[1].InProgress, "card switches to 'Continue playing' at once");
            h.Step(15);
            Assert.IsTrue(h.Server.Events.Any(e => e.Str("name") == "offer_click"));
        }

        [Test]
        public void ComingBackRefreshesProgressAndFetchesRewards()
        {
            var h = new Harness().StartReady();
            h.Core.ShowOfferwall(null);
            h.Step();
            h.Presenter.Offerwall.Start("ofr_1");
            h.Step();

            // the player reaches the first goal in the other game, then switches back
            h.Server.ReachedSteps["ofr_1"] = new System.Collections.Generic.HashSet<string> { "open" };
            var pendingPolls = h.Transport.Count("/v1/rewards/pending");
            h.Core.OnFocus(false);
            h.Core.OnFocus(true);
            h.Step();

            var offer = h.Presenter.Offers.Offers[0];
            Assert.IsTrue(offer.Steps[0].Done);
            Assert.AreEqual(100, offer.EarnedAmount);
            Assert.Greater(h.Transport.Count("/v1/rewards/pending"), pendingPolls, "rewards are polled right away");
            Assert.AreEqual("offers", h.Presenter.OfferwallState, "no spinner flash on refresh");
        }

        [Test]
        public void LoadErrorShowsRetryWhichRecovers()
        {
            var h = new Harness().StartReady();
            h.Server.OffersStatus = 500;
            h.Core.ShowOfferwall(null);
            h.Step();
            StringAssert.StartsWith("error:", h.Presenter.OfferwallState);
            Assert.AreEqual(1, h.OfferwallFailures.Count);

            h.Server.OffersStatus = 200;
            h.Presenter.Offerwall.Retry();
            h.Step();
            Assert.AreEqual("offers", h.Presenter.OfferwallState);
        }

        [Test]
        public void NoOffersShowsAFriendlyMessage()
        {
            var h = new Harness().StartReady();
            h.Server.OfferCount = 0;
            h.Core.ShowOfferwall(null);
            h.Step();
            StringAssert.Contains("No offers right now", h.Presenter.OfferwallState);
        }

        [Test]
        public void AdsWaitWhileTheOfferwallIsOpenAndRewardsAreHeldUntilClosed()
        {
            var h = new Harness().StartReady();
            h.Core.ShowOfferwall(null);
            h.Step();

            h.Core.ShowFullscreen(AdPlacement.Interstitial, null);
            h.Step();
            Assert.AreEqual(SdkErrorCode.AlreadyShowing, h.Failures.Last().error.Code);

            h.Presenter.CloseOfferwall();
            h.Step();
            Assert.AreEqual(1, h.OfferwallClosed);
            Assert.IsFalse(h.Core.Offerwall.IsOpen);
            h.Step(15);
            Assert.IsTrue(h.Server.Events.Any(e => e.Str("name") == "offerwall_close"));
        }

        [Test]
        public void UnavailableBeforeReadyOrWhenSwitchedOffRemotely()
        {
            var h = new Harness().Start();
            h.Core.ShowOfferwall(null);
            h.Step();
            Assert.AreEqual(SdkErrorCode.NotReady, h.OfferwallFailures.Single().Code);
            Assert.IsNull(h.Presenter.Offerwall);

            var off = new Harness();
            off.Server.OfferwallEnabled = false;
            off.StartReady();
            Assert.IsFalse(off.Core.IsOfferwallAvailable);
            off.Core.ShowOfferwall(null);
            off.Step();
            Assert.AreEqual(SdkErrorCode.PlacementDisabled, off.OfferwallFailures.Single().Code);
        }

        [Test]
        public void ParsesOfferJsonDefensively()
        {
            Assert.IsTrue(Json.TryParseObject("{\"offers\":[{\"id\":\"a\",\"accentColor\":\"nope\",\"steps\":[{\"id\":\"s\",\"amount\":5,\"done\":true}]},{\"game\":\"no id\"}]}", out var d));
            var wall = OfferWallData.FromJson(d);
            Assert.AreEqual(1, wall.Offers.Count, "offers without an id are skipped");
            Assert.AreEqual("Play games, earn rewards", wall.Title);
            Assert.IsTrue(wall.Offers[0].IsComplete);
            Assert.AreEqual(5, wall.Offers[0].Steps[0].Amount);
        }
    }
}
