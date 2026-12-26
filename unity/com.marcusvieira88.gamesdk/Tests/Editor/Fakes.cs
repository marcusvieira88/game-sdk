using System;
using System.Collections.Generic;
using System.Linq;
using Marcusvieira88.GameAds.Internal;
using UnityEngine;

namespace Marcusvieira88.GameAds.Tests
{
    internal sealed class FakeClock : IClock
    {
        public double Now { get; private set; } = 100;
        public DateTime UtcNow { get; private set; } = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        public void Advance(double seconds)
        {
            Now += seconds;
            UtcNow = UtcNow.AddSeconds(seconds);
        }
    }

    /// <summary>Records requests and answers them on <see cref="Pump"/>, like a network that responds "later".</summary>
    internal sealed class FakeTransport : ITransport
    {
        private readonly Queue<Action> pending = new Queue<Action>();
        public readonly List<HttpRequest> Requests = new List<HttpRequest>();
        public Func<HttpRequest, HttpResponse> Handler = _ => HttpResponse.NetworkError("no handler");
        public bool FailImages;

        public void Send(HttpRequest request, Action<HttpResponse> done)
        {
            Requests.Add(request);
            pending.Enqueue(() => done(Handler(request)));
        }

        public void DownloadTexture(string url, Action<Texture2D, string> done) =>
            pending.Enqueue(() =>
            {
                if (FailImages) done(null, "image server down");
                else done(new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave }, null);
            });

        public void Pump()
        {
            var guard = 0;
            while (pending.Count > 0 && guard++ < 1000) pending.Dequeue()();
        }

        public int Count(string path) => Requests.Count(r => new Uri(r.Url).AbsolutePath == path);
    }

    /// <summary>An in-memory imitation of the real API, including its rules (completion before claim, idempotent grants).</summary>
    internal sealed class FakeApi
    {
        private readonly FakeClock clock;
        private int counter;
        private int sessionEpoch;

        public FakeApi(FakeClock clock) => this.clock = clock;

        public long InitStatus = 200;
        public long AdStatus = 200;
        public long EventsStatus = 200;
        public long AckStatus = 200;
        public bool Enabled = true;
        public bool OfferwallEnabled = true;
        public long OffersStatus = 200;
        public int OfferCount = 3;
        public readonly HashSet<string> StartedOffers = new HashSet<string>();
        /// <summary>Offer goals the "advertiser" has reported: offerId -> step ids.</summary>
        public readonly Dictionary<string, HashSet<string>> ReachedSteps = new Dictionary<string, HashSet<string>>();
        public float InterstitialIntervalSec = 20;
        public double AdTtlSec = 1800;

        public readonly List<Dictionary<string, object>> Events = new List<Dictionary<string, object>>();
        public readonly HashSet<string> SeenEventIds = new HashSet<string>();
        public readonly HashSet<string> Completed = new HashSet<string>();
        public readonly Dictionary<string, string> GrantByImpression = new Dictionary<string, string>();
        public readonly HashSet<string> Acked = new HashSet<string>();
        public readonly Dictionary<string, string> Placements = new Dictionary<string, string>();

        /// <summary>Makes every token issued so far invalid (as if they expired).</summary>
        public void ExpireSessions() => sessionEpoch++;

        public IEnumerable<string> EventTypesFor(string impressionId) =>
            Events.Where(e => e.Str("impressionId") == impressionId).Select(e => e.Str("type"));

        public HttpResponse Handle(HttpRequest r)
        {
            var uri = new Uri(r.Url);
            var body = r.Body != null && Json.TryParseObject(r.Body, out var b) ? b : new Dictionary<string, object>();
            if (uri.AbsolutePath != "/v1/init")
            {
                r.Headers.TryGetValue("Authorization", out var auth);
                if (auth != $"Bearer tok-{sessionEpoch}") return Status(401);
            }

            switch (uri.AbsolutePath)
            {
                case "/v1/init":
                    if (InitStatus == 0) return HttpResponse.NetworkError("Cannot connect to destination host");
                    if (InitStatus != 200) return Status(InitStatus);
                    return Ok(new Dictionary<string, object>
                    {
                        ["sessionToken"] = $"tok-{sessionEpoch}",
                        ["expiresInSec"] = 3600,
                        ["config"] = new Dictionary<string, object>
                        {
                            ["enabled"] = Enabled,
                            ["disabledReason"] = Enabled ? null : "maintenance",
                            ["placements"] = new Dictionary<string, object>
                            {
                                ["banner"] = new Dictionary<string, object> { ["enabled"] = true, ["intervalSec"] = 30 },
                                ["interstitial"] = new Dictionary<string, object> { ["enabled"] = true, ["intervalSec"] = InterstitialIntervalSec },
                                ["rewarded"] = new Dictionary<string, object> { ["enabled"] = true, ["intervalSec"] = 0 },
                            },
                            ["offerwall"] = new Dictionary<string, object> { ["enabled"] = OfferwallEnabled },
                            ["rewardPollIntervalSec"] = 30,
                            ["eventFlushIntervalSec"] = 10,
                            ["eventBatchSize"] = 20,
                        },
                    });

                case "/v1/ads":
                {
                    if (AdStatus != 200) return Status(AdStatus);
                    var placement = uri.Query.Split('=').Last();
                    var id = $"imp_{++counter}";
                    Placements[id] = placement;
                    var ad = new Dictionary<string, object>
                    {
                        ["impressionId"] = id,
                        ["adId"] = $"crv_{placement}",
                        ["campaignId"] = "cmp_test",
                        ["placement"] = placement,
                        ["advertiser"] = "Test Advertiser",
                        ["title"] = "Test Title",
                        ["body"] = "Body",
                        ["cta"] = "Go",
                        ["imageUrl"] = "http://localhost:3000/creatives/test.png",
                        ["clickUrl"] = "https://example.com/test",
                        ["durationSec"] = placement == "rewarded" ? 8 : 4,
                        ["reward"] = placement == "rewarded"
                            ? new Dictionary<string, object> { ["type"] = "points", ["amount"] = 250, ["label"] = "+250 points" }
                            : null,
                        ["expiresAt"] = clock.UtcNow.AddSeconds(AdTtlSec),
                    };
                    return Ok(ad);
                }

                case "/v1/events":
                {
                    if (EventsStatus != 200) return Status(EventsStatus);
                    int accepted = 0, duplicates = 0;
                    foreach (var item in body.Arr("events"))
                    {
                        var e = (Dictionary<string, object>)item;
                        if (!SeenEventIds.Add(e.Str("eventId"))) { duplicates++; continue; }
                        accepted++;
                        Events.Add(e);
                        if (e.Str("type") == "complete") Completed.Add(e.Str("impressionId"));
                    }
                    return Ok(new Dictionary<string, object> { ["accepted"] = accepted, ["duplicates"] = duplicates, ["rejected"] = 0 });
                }

                case "/v1/rewards/claim":
                {
                    var imp = body.Str("impressionId");
                    if (!Placements.TryGetValue(imp ?? "", out var placement) || placement != "rewarded") return Status(404);
                    if (!Completed.Contains(imp)) return Status(409);
                    if (!GrantByImpression.TryGetValue(imp, out var grantId))
                        GrantByImpression[imp] = grantId = $"grt_{++counter}";
                    return Ok(Grant(grantId, imp));
                }

                case "/v1/offers":
                {
                    if (OffersStatus != 200) return Status(OffersStatus);
                    var offers = new List<object>();
                    for (var i = 1; i <= OfferCount; i++) offers.Add(Offer($"ofr_{i}"));
                    return Ok(new Dictionary<string, object> { ["title"] = "Play games, earn rewards", ["subtitle"] = "Sub", ["offers"] = offers });
                }

                case "/v1/rewards/pending":
                    return Ok(GrantByImpression.Where(g => !Acked.Contains(g.Value)).Select(g => (object)Grant(g.Value, g.Key)).ToList());

                case "/v1/rewards/ack":
                {
                    if (AckStatus != 200) return Status(AckStatus);
                    var n = 0;
                    foreach (var id in body.Arr("grantIds")) if (Acked.Add((string)id)) n++;
                    return Ok(new Dictionary<string, object> { ["acknowledged"] = n });
                }
            }
            if (uri.AbsolutePath.StartsWith("/v1/offers/") && uri.AbsolutePath.EndsWith("/start") && r.Method == "POST")
            {
                var id = uri.AbsolutePath.Split('/')[3];
                StartedOffers.Add(id);
                return Ok(new Dictionary<string, object> { ["clickId"] = "clk_" + id, ["clickUrl"] = $"http://localhost:3000/store/{id}?click=clk_{id}" });
            }
            return Status(404);
        }

        private Dictionary<string, object> Offer(string id)
        {
            ReachedSteps.TryGetValue(id, out var reached);
            var steps = new List<object>();
            var earned = 0;
            foreach (var (stepId, amount) in new[] { ("open", 100), ("level-10", 400), ("level-40", 1500) })
            {
                var done = reached != null && reached.Contains(stepId);
                if (done) earned += amount;
                steps.Add(new Dictionary<string, object> { ["id"] = stepId, ["title"] = stepId, ["amount"] = amount, ["done"] = done });
            }
            return new Dictionary<string, object>
            {
                ["id"] = id,
                ["advertiser"] = "Studio",
                ["game"] = "Game " + id,
                ["tagline"] = "Fun",
                ["iconUrl"] = $"http://localhost:3000/creatives/{id}-icon.png",
                ["heroUrl"] = $"http://localhost:3000/creatives/{id}-hero.png",
                ["accentColor"] = "#E8487F",
                ["rewardType"] = "points",
                ["rewardUnit"] = "points",
                ["totalAmount"] = 2000,
                ["earnedAmount"] = earned,
                ["status"] = StartedOffers.Contains(id) ? "in_progress" : "new",
                ["steps"] = steps,
            };
        }

        private static Dictionary<string, object> Grant(string id, string imp) => new Dictionary<string, object>
        {
            ["id"] = id,
            ["impressionId"] = imp,
            ["rewardType"] = "points",
            ["amount"] = 250,
            ["label"] = "+250 points",
            ["createdAt"] = "2026-06-01T12:00:00.000Z",
        };

        private static HttpResponse Ok(object body) => new HttpResponse { Status = 200, Body = Json.Serialize(body) };
        private static HttpResponse Status(long status) => new HttpResponse { Status = status, Body = "{\"message\":\"status " + status + "\"}" };
    }

    internal sealed class FakePresenter : IAdPresenter
    {
        public PresenterCallbacks Fullscreen;
        public PresenterCallbacks Banner;
        public LoadedAd FullscreenAd;
        public LoadedAd BannerAd;
        public int BannersShown;

        public bool IsShowingFullscreen => Fullscreen != null || Offerwall != null;
        public bool IsShowingOfferwall => Offerwall != null;

        public OfferwallCallbacks Offerwall;
        public OfferWallData Offers;
        public string OfferwallState; // "loading", "error: ...", "offers"
        public int OfferRenders;

        public void ShowOfferwall(OfferwallCallbacks callbacks)
        {
            Offerwall = callbacks;
            OfferwallState = "open";
        }

        public void SetOfferwallLoading() => OfferwallState = "loading";
        public void SetOfferwallError(string message) => OfferwallState = "error: " + message;

        public void SetOffers(OfferWallData wall)
        {
            Offers = wall;
            OfferwallState = "offers";
            OfferRenders++;
        }

        public void CloseOfferwall()
        {
            var cb = Offerwall;
            Offerwall = null;
            Offers = null;
            OfferwallState = null;
            cb?.Closed?.Invoke();
        }

        public void ShowFullscreen(LoadedAd ad, PresenterCallbacks callbacks)
        {
            Fullscreen = callbacks;
            FullscreenAd = ad;
            callbacks.Shown?.Invoke();
        }

        public void ShowBanner(RectTransform slot, LoadedAd ad, PresenterCallbacks callbacks)
        {
            Banner = callbacks;
            BannerAd = ad;
            BannersShown++;
        }

        public void HideBanner()
        {
            Banner = null;
            BannerAd = null;
        }

        public void Complete() => Fullscreen.Completed?.Invoke();
        public void Click() => Fullscreen.Clicked?.Invoke();

        public void Close()
        {
            var cb = Fullscreen;
            Fullscreen = null;
            FullscreenAd = null;
            cb.Closed?.Invoke();
        }

        public void Tick(double now) { }
        public void Dispose() { }
    }

    /// <summary>Wires an SdkCore to fakes and records everything it raises.</summary>
    internal sealed class Harness
    {
        public readonly FakeClock Clock;
        public readonly FakeApi Server;
        public readonly FakeTransport Transport = new FakeTransport();
        public readonly MemoryStorage Storage;
        public readonly FakePresenter Presenter = new FakePresenter();
        public readonly SdkCore Core;
        public readonly List<RewardGrant> Grants = new List<RewardGrant>();
        public readonly List<SdkStatus> Statuses = new List<SdkStatus>();
        public readonly List<(AdPlacement placement, SdkError error)> Failures = new List<(AdPlacement, SdkError)>();
        public readonly List<AdInfo> Shown = new List<AdInfo>(), Closed = new List<AdInfo>(), Clicked = new List<AdInfo>();
        public readonly List<SdkError> Errors = new List<SdkError>();
        public readonly List<string> OpenedUrls = new List<string>();
        public int OfferwallOpened, OfferwallClosed;
        public readonly List<SdkError> OfferwallFailures = new List<SdkError>();

        public Harness(MemoryStorage storage = null, FakeApi server = null, FakeClock clock = null)
        {
            Clock = clock ?? new FakeClock();
            Server = server ?? new FakeApi(Clock);
            Storage = storage ?? new MemoryStorage();
            Transport.Handler = r => Server.Handle(r);
            Core = new SdkCore(Transport, Storage, Clock, Presenter, new SdkLogger { WriteToConsole = false });
            Core.OpenUrl = OpenedUrls.Add;
            Core.RewardGrantRequested += Grants.Add;
            Core.StatusChanged += Statuses.Add;
            Core.AdFailed += (p, e) => Failures.Add((p, e));
            Core.AdShown += Shown.Add;
            Core.AdClosed += Closed.Add;
            Core.AdClicked += Clicked.Add;
            Core.Error += Errors.Add;
            Core.OfferwallOpened += () => OfferwallOpened++;
            Core.OfferwallClosed += () => OfferwallClosed++;
            Core.OfferwallFailed += OfferwallFailures.Add;
        }

        public SdkState State => Core.Status.State;

        public Harness Start(Action<GameSdkConfig> tweak = null)
        {
            var config = new GameSdkConfig { AppKey = "app_test", ConsentGiven = true, LogLevel = SdkLogLevel.Verbose };
            tweak?.Invoke(config);
            Core.Start(config);
            return this;
        }

        /// <summary>Advance time, run the SDK loop and deliver network responses, a few times over.</summary>
        public Harness Step(double seconds = 0.1, int rounds = 4)
        {
            for (var i = 0; i < rounds; i++)
            {
                Clock.Advance(seconds / rounds);
                Core.Tick();
                Transport.Pump();
                Core.Tick();
            }
            return this;
        }

        public Harness StartReady()
        {
            Start().Step();
            if (State != SdkState.Ready) throw new InvalidOperationException("Harness did not reach Ready: " + Core.Status);
            return this;
        }

        public void WatchRewardedToTheEnd()
        {
            Core.ShowFullscreen(AdPlacement.Rewarded, "test");
            Presenter.Complete();
            Step();
            Presenter.Close();
            Step();
        }
    }
}
