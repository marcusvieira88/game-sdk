using System;
using System.Collections.Generic;
using UnityEngine;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// The SDK's brain: lifecycle state machine, session management and ad show flows. Plain C# (no MonoBehaviour)
    /// driven by <see cref="Tick"/>, with network, storage, time and rendering injected, so it runs in unit tests.
    /// </summary>
    internal sealed class SdkCore
    {
        public const string Version = "0.2.0";
        private const double SessionRefreshMarginSec = 120;
        private const double DisabledRecheckSec = 300;

        public readonly SdkLogger Log;
        public readonly MainThreadDispatcher Dispatcher;
        public readonly ApiClient Api;
        public readonly AdCache Ads;
        public readonly EventQueue Events;
        public readonly RewardManager Rewards;
        public readonly FrequencyCapper Caps = new FrequencyCapper();
        public readonly OfferwallController Offerwall;

        private readonly IStorage storage;
        private readonly IClock clock;
        private readonly IAdPresenter presenter;
        private readonly List<Action<bool>> reauthWaiters = new List<Action<bool>>();

        private GameSdkConfig config;
        private string installId;
        private bool initInFlight;
        private int initFailures;
        private double nextInitAt;
        private double sessionExpiresAt;

        private bool bannerRequested;
        private RectTransform bannerSlot;
        private LoadedAd bannerAd;
        private double bannerShownAt;

        public SdkCore(ITransport transport, IStorage storage, IClock clock, IAdPresenter presenter, SdkLogger log = null)
        {
            this.storage = storage;
            this.clock = clock;
            this.presenter = presenter;
            Log = log ?? new SdkLogger();
            Dispatcher = new MainThreadDispatcher(Log);
            Api = new ApiClient(transport, Log) { Reauthenticate = Reauthenticate };
            Ads = new AdCache(Api, transport, clock, Log) { IsEnabled = p => Config.For(p).Enabled };
            Events = new EventQueue(Api, storage, clock, Log);
            Rewards = new RewardManager(Api, Events, storage, clock, Log) { CanRaise = () => !presenter.IsShowingFullscreen };

            Offerwall = new OfferwallController(Api, transport, presenter, Events, Rewards, Log, () => OpenUrl);
            Offerwall.Opened += () => Post(() => OfferwallOpened?.Invoke());
            Offerwall.Closed += () => Post(() => OfferwallClosed?.Invoke());
            Offerwall.Failed += e => Post(() => OfferwallFailed?.Invoke(e));

            Ads.Loaded += info => Post(() => AdLoaded?.Invoke(info));
            Ads.Failed += (p, e) => Post(() => AdFailed?.Invoke(p, e));
            Rewards.GrantRequested += g => Post(() => RewardGrantRequested?.Invoke(g));
        }

        public event Action<SdkStatus> StatusChanged;
        public event Action<AdInfo> AdLoaded, AdShown, AdClicked, AdClosed;
        public event Action<AdPlacement, SdkError> AdFailed;
        public event Action<RewardGrant> RewardGrantRequested;
        public event Action<SdkError> Error;
        public event Action OfferwallOpened, OfferwallClosed;
        public event Action<SdkError> OfferwallFailed;

        /// <summary>Opening click URLs is swappable so tests don't launch a browser.</summary>
        public Action<string> OpenUrl { get; set; } = Application.OpenURL;

        public SdkStatus Status { get; private set; } = SdkStatus.NotInitialized;
        public RemoteConfig Config { get; private set; } = new RemoteConfig();
        public string InstallId => installId;

        // ---------------------------------------------------------------- lifecycle

        public void Start(GameSdkConfig cfg)
        {
            config = (cfg ?? new GameSdkConfig()).Clone();
            Log.Level = config.LogLevel;

            if (string.IsNullOrWhiteSpace(config.AppKey))
            {
                Fatal("missing_app_key", "No app key configured. Set one in Tools > Game SDK > Settings or pass GameSdkConfig.AppKey.");
                return;
            }
            var baseUrl = config.ResolveBaseUrl();
            if (baseUrl == null)
            {
                Fatal("missing_base_url", "Production environment needs GameSdkConfig.BaseUrl.");
                return;
            }

            Api.BaseUrl = baseUrl;
            Api.AppKey = config.AppKey.Trim();
            installId = IdentityStore.GetOrCreateInstallId(storage);
            Events.Restore();
            Rewards.Restore();
            Log.Info($"Starting v{Version} against {baseUrl}");
            SetStatus(new SdkStatus(SdkState.Initializing));
            nextInitAt = clock.Now;
        }

        public void Tick()
        {
            var now = clock.Now;
            var state = Status.State;

            if (!initInFlight && now >= nextInitAt)
            {
                var needsSession = state == SdkState.Initializing;
                var sessionExpiring = state == SdkState.Ready && now >= sessionExpiresAt - SessionRefreshMarginSec;
                var recheckDisabled = state == SdkState.Disabled && Status.Reason != "sdk_outdated";
                if (needsSession || sessionExpiring || recheckDisabled) SendInit();
            }

            Ads.Tick();
            Events.Tick();
            Rewards.Tick();
            presenter.Tick(now);
            TickBanner(now);
            Dispatcher.Drain();
        }

        public void OnPause(bool paused)
        {
            if (paused)
            {
                Events.Save();
                Rewards.Save();
                Events.FlushNow();
            }
            else
            {
                Rewards.PollSoon();
            }
        }

        /// <summary>Back from another app (e.g. the store page): fetch rewards and refresh the offer wall.</summary>
        public void OnFocus(bool focused)
        {
            if (!focused || Status.State != SdkState.Ready) return;
            Rewards.PollSoon();
            Offerwall.Refresh();
        }

        public void Shutdown()
        {
            Offerwall.Close();
            Events.Save();
            Rewards.Save();
            Ads.Active = false;
            Ads.Clear();
            presenter.HideBanner();
            presenter.Dispose();
            bannerAd?.Dispose();
            bannerAd = null;
            Events.Active = Rewards.Active = false;
        }

        // ---------------------------------------------------------------- session

        private void SendInit()
        {
            initInFlight = true;
            var body = new Dictionary<string, object>
            {
                ["installId"] = installId,
                ["platform"] = PlatformName(),
                ["sdkVersion"] = Version,
                ["consent"] = config.ConsentGiven,
            };
            if (!string.IsNullOrWhiteSpace(config.UserId)) body["userId"] = config.UserId.Trim();

            Api.Init(body, response =>
            {
                initInFlight = false;
                if (response.Ok && Json.TryParseObject(response.Body, out var d) && !string.IsNullOrEmpty(d.Str("sessionToken")))
                {
                    OnSession(d);
                    FinishReauth(true);
                    return;
                }
                FinishReauth(false);

                if (response.Status == 401 || response.Status == 403)
                {
                    Fatal("invalid_app_key", $"The server rejected app key '{config.AppKey}'.");
                    return;
                }
                if (response.Status == 426)
                {
                    Disable("sdk_outdated");
                    RaiseError(new SdkError(SdkErrorCode.Disabled, Errors.FromResponse(response, "Init").Message, 426));
                    return;
                }
                if (response.Status == 400)
                {
                    Fatal("bad_request", Errors.FromResponse(response, "Init").Message);
                    return;
                }

                initFailures++;
                var delay = Math.Min(60, 2 * Math.Pow(2, initFailures - 1));
                nextInitAt = clock.Now + delay;
                var error = Errors.FromResponse(response, "Init");
                if (initFailures == 1)
                {
                    Log.Warn($"Ad server not reachable ({error.Message}); retrying in the background");
                    RaiseError(error);
                }
                else
                {
                    Log.Verbose($"Init retry {initFailures} failed; next in {delay:0}s");
                }
            });
        }

        private void OnSession(Dictionary<string, object> d)
        {
            Api.SessionToken = d.Str("sessionToken");
            sessionExpiresAt = clock.Now + d.Num("expiresInSec", 3600);
            initFailures = 0;
            Config = RemoteConfig.FromJson(d.Obj("config"));
            Events.FlushIntervalSec = Config.EventFlushIntervalSec;
            Events.BatchSize = Config.EventBatchSize;
            Rewards.PollIntervalSec = Config.RewardPollIntervalSec;

            // Events and rewards keep flowing with a valid session, even when ads are switched off.
            Events.Active = Rewards.Active = true;
            if (!Config.Enabled)
            {
                Disable(Config.DisabledReason ?? "disabled_remotely");
                return;
            }

            Ads.Active = true;
            if (config.AutoPreload)
            {
                Ads.Want(AdPlacement.Interstitial);
                Ads.Want(AdPlacement.Rewarded);
            }
            if (Status.State != SdkState.Ready)
            {
                Rewards.PollSoon();
                Log.Info($"Ready (install {installId.Substring(0, 8)})");
                SetStatus(new SdkStatus(SdkState.Ready));
            }
        }

        private void Reauthenticate(Action<bool> done)
        {
            reauthWaiters.Add(done);
            if (!initInFlight) SendInit();
        }

        private void FinishReauth(bool ok)
        {
            if (reauthWaiters.Count == 0) return;
            var waiters = reauthWaiters.ToArray();
            reauthWaiters.Clear();
            foreach (var w in waiters) w(ok);
        }

        private void Disable(string reason)
        {
            Offerwall.Close();
            Ads.Active = false;
            Ads.Clear();
            ClearBanner();
            nextInitAt = clock.Now + DisabledRecheckSec;
            if (Status.State == SdkState.Disabled && Status.Reason == reason) return;
            Log.Warn($"Ads disabled: {reason}");
            SetStatus(new SdkStatus(SdkState.Disabled, reason));
        }

        private void Fatal(string reason, string message)
        {
            Log.Error(message);
            SetStatus(new SdkStatus(SdkState.Error, reason));
            RaiseError(new SdkError(reason == "invalid_app_key" ? SdkErrorCode.Unauthorized : SdkErrorCode.InvalidConfig, message));
            nextInitAt = double.MaxValue;
        }

        // ---------------------------------------------------------------- ads

        public bool IsAdReady(AdPlacement p) =>
            Status.State == SdkState.Ready && Config.For(p).Enabled && Ads.IsReady(p);

        public void LoadAd(AdPlacement p)
        {
            if (!CheckUsable(p)) return;
            Ads.Want(p);
        }

        public void ShowFullscreen(AdPlacement p, string context)
        {
            if (p == AdPlacement.Banner)
            {
                FailAd(p, SdkErrorCode.InvalidArgument, "Use ShowBanner for banners");
                return;
            }
            if (!CheckUsable(p)) return;
            if (presenter.IsShowingFullscreen)
            {
                FailAd(p, SdkErrorCode.AlreadyShowing, "Another full-screen ad is on screen");
                return;
            }
            var interval = Config.For(p).IntervalSec;
            if (!Caps.CanShow(p, interval, clock.Now))
            {
                FailAd(p, SdkErrorCode.FrequencyCapped, $"Too soon; next {p} allowed in {Caps.SecondsUntilAllowed(p, interval, clock.Now):0}s");
                return;
            }
            var ad = Ads.Take(p);
            if (ad == null)
            {
                Ads.Want(p);
                FailAd(p, SdkErrorCode.NotReady, $"No {p} ad loaded yet (check IsAdReady first)");
                return;
            }

            var info = ad.Data.ToInfo();
            var impressionId = ad.Data.ImpressionId;
            var props = string.IsNullOrEmpty(context) ? null : new Dictionary<string, object> { ["context"] = context };
            var completed = false;
            var pausedAudio = false;

            presenter.ShowFullscreen(ad, new PresenterCallbacks
            {
                Shown = () =>
                {
                    Events.Track("impression", impressionId, props: props);
                    Events.Track("viewable", impressionId);
                    Caps.MarkShown(p, clock.Now);
                    if (config.PauseAudioDuringAds && !AudioListener.pause)
                    {
                        AudioListener.pause = true;
                        pausedAudio = true;
                    }
                    Post(() => AdShown?.Invoke(info));
                },
                Clicked = () => Click(ad.Data, info),
                Completed = () =>
                {
                    if (completed) return;
                    completed = true;
                    Events.Track("complete", impressionId);
                    if (p == AdPlacement.Rewarded && ad.Data.Reward != null) Rewards.QueueClaim(impressionId);
                },
                Closed = () =>
                {
                    Events.Track("close", impressionId, props: new Dictionary<string, object> { ["completed"] = completed });
                    if (pausedAudio) AudioListener.pause = false;
                    ad.Dispose();
                    Post(() => AdClosed?.Invoke(info));
                    Ads.Want(p);
                },
            });
        }

        public void ShowBanner(RectTransform slot)
        {
            if (slot == null)
            {
                FailAd(AdPlacement.Banner, SdkErrorCode.InvalidArgument, "ShowBanner needs a RectTransform slot");
                return;
            }
            if (!CheckUsable(AdPlacement.Banner)) return;
            if (bannerSlot != slot) ClearBanner();
            bannerRequested = true;
            bannerSlot = slot;
            Ads.Want(AdPlacement.Banner);
        }

        public void HideBanner()
        {
            bannerRequested = false;
            ClearBanner();
        }

        private void TickBanner(double now)
        {
            if (!bannerRequested) return;
            if (bannerSlot == null) // destroyed with its scene
            {
                bannerRequested = false;
                ClearBanner();
                return;
            }
            if (Status.State != SdkState.Ready || !bannerSlot.gameObject.activeInHierarchy) return;
            var refresh = Math.Max(10, Config.For(AdPlacement.Banner).IntervalSec);
            var due = bannerAd == null || now - bannerShownAt >= refresh;
            if (due && Ads.IsReady(AdPlacement.Banner)) PresentBanner(now);
        }

        private void PresentBanner(double now)
        {
            var ad = Ads.Take(AdPlacement.Banner);
            var info = ad.Data.ToInfo();
            var previous = bannerAd;
            bannerAd = ad;
            bannerShownAt = now;
            presenter.ShowBanner(bannerSlot, ad, new PresenterCallbacks { Clicked = () => Click(ad.Data, info) });
            previous?.Dispose();
            Events.Track("impression", ad.Data.ImpressionId);
            Events.Track("viewable", ad.Data.ImpressionId);
            Post(() => AdShown?.Invoke(info));
        }

        private void ClearBanner()
        {
            presenter.HideBanner();
            bannerAd?.Dispose();
            bannerAd = null;
            bannerSlot = null;
        }

        private void Click(AdData data, AdInfo info)
        {
            Events.Track("click", data.ImpressionId);
            Events.FlushNow();
            Post(() => AdClicked?.Invoke(info));
            if (!string.IsNullOrEmpty(data.ClickUrl)) OpenUrl(data.ClickUrl);
        }

        private bool CheckUsable(AdPlacement p)
        {
            switch (Status.State)
            {
                case SdkState.Ready:
                    if (Config.For(p).Enabled) return true;
                    FailAd(p, SdkErrorCode.PlacementDisabled, $"{p} is switched off in remote config");
                    return false;
                case SdkState.Initializing:
                    FailAd(p, SdkErrorCode.NotReady, "SDK is still initializing");
                    return false;
                case SdkState.Disabled:
                    FailAd(p, SdkErrorCode.Disabled, $"Ads are disabled ({Status.Reason})");
                    return false;
                default:
                    FailAd(p, SdkErrorCode.NotInitialized, $"SDK is not initialized ({Status})");
                    return false;
            }
        }

        // ---------------------------------------------------------------- offer wall

        public bool IsOfferwallAvailable => Status.State == SdkState.Ready && Config.OfferwallEnabled;

        public void ShowOfferwall(string context)
        {
            SdkError error = null;
            if (Status.State != SdkState.Ready) error = new SdkError(SdkErrorCode.NotReady, $"SDK is not ready ({Status})");
            else if (!Config.OfferwallEnabled) error = new SdkError(SdkErrorCode.PlacementDisabled, "The offer wall is switched off in remote config");
            else if (presenter.IsShowingFullscreen) error = new SdkError(SdkErrorCode.AlreadyShowing, "Something else is already on screen");
            if (error != null)
            {
                Log.Verbose("Offer wall: " + error.Message);
                Post(() => OfferwallFailed?.Invoke(error));
                return;
            }
            Offerwall.Open(context);
        }

        // ---------------------------------------------------------------- misc

        public void TrackEvent(string name, IDictionary<string, object> props)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                Log.Warn("TrackEvent needs a name");
                return;
            }
            Events.Track("custom", name: name.Length > 64 ? name.Substring(0, 64) : name, props: props);
        }

        public void AcknowledgeGrant(string grantId) => Rewards.Acknowledge(grantId);

        public void ReportInternal(string operation, Exception e)
        {
            Log.Error($"Internal error in {operation}: {e}");
            RaiseError(new SdkError(SdkErrorCode.Internal, $"{operation}: {e.Message}"));
        }

        private void FailAd(AdPlacement p, SdkErrorCode code, string message)
        {
            Log.Verbose($"{p}: {message}");
            var error = new SdkError(code, message);
            Post(() => AdFailed?.Invoke(p, error));
        }

        private void RaiseError(SdkError error) => Post(() => Error?.Invoke(error));

        private void SetStatus(SdkStatus status)
        {
            Status = status;
            Post(() => StatusChanged?.Invoke(status));
        }

        private void Post(Action action) => Dispatcher.Post(action);

        private static string PlatformName()
        {
            if (Application.isEditor) return "editor";
            switch (Application.platform)
            {
                case RuntimePlatform.OSXPlayer: return "macos";
                case RuntimePlatform.WindowsPlayer: return "windows";
                case RuntimePlatform.LinuxPlayer: return "linux";
                case RuntimePlatform.Android: return "android";
                case RuntimePlatform.IPhonePlayer: return "ios";
                case RuntimePlatform.WebGLPlayer: return "webgl";
                default: return "macos";
            }
        }
    }
}
