using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Marcusvieira88.GameAds.Internal;
using UnityEngine;

namespace Marcusvieira88.GameAds
{
    /// <summary>
    /// The SDK's only entry point. Every method is safe to call at any time: none of them throw, and problems are
    /// reported through <see cref="OnError"/>, <see cref="OnAdFailed"/> and the log. Events are raised on the Unity
    /// main thread, on the frame after the change that caused them.
    /// </summary>
    /// <example>
    /// <code>
    /// GameSdk.OnRewardGrantRequested += grant => { Credit(grant); GameSdk.AcknowledgeGrant(grant.Id); };
    /// GameSdk.Initialize(new GameSdkConfig { AppKey = "app_dogpark_dev", ConsentGiven = true });
    /// if (GameSdk.IsAdReady(AdPlacement.Rewarded)) GameSdk.ShowRewarded("double_points");
    /// </code>
    /// </example>
    public static class GameSdk
    {
        public const string Version = SdkCore.Version;

        private static SdkCore core;
        private static SdkRunner runner;

        /// <summary>Tests point this at a temporary folder so they never touch the real SDK state.</summary>
        internal static string StorageDirectoryOverride;

        internal static SdkCore Core => core;

        public static event Action<SdkStatus> OnStatusChanged;
        public static event Action<AdInfo> OnAdLoaded;
        public static event Action<AdInfo> OnAdShown;
        public static event Action<AdInfo> OnAdClicked;
        public static event Action<AdInfo> OnAdClosed;
        public static event Action<AdPlacement, SdkError> OnAdFailed;

        /// <summary>Credit the player, then call <see cref="AcknowledgeGrant"/>. May repeat after a restart: de-duplicate by id.</summary>
        public static event Action<RewardGrant> OnRewardGrantRequested;

        /// <summary>The full-page offer wall opened. Pause the game here, like for a full-screen ad.</summary>
        public static event Action OnOfferwallOpened;
        /// <summary>The offer wall closed. Rewards for reached goals arrive later through <see cref="OnRewardGrantRequested"/>.</summary>
        public static event Action OnOfferwallClosed;
        /// <summary>The offer wall could not open, or offers could not be loaded or started.</summary>
        public static event Action<SdkError> OnOfferwallFailed;

        public static event Action<SdkError> OnError;

        /// <summary>Every SDK log line at or above the configured level, for routing into the game's own logging.</summary>
        public static event Action<SdkLogLevel, string> OnLog;

        public static SdkStatus Status => core != null ? core.Status : SdkStatus.NotInitialized;
        public static bool IsInitialized => core != null;

        /// <summary>Starts the SDK. Call once, early (for example from your bootstrap). Pass null to use the project settings.</summary>
        public static void Initialize(GameSdkConfig config = null)
        {
            try
            {
                if (core != null)
                {
                    core.Log.Warn("Initialize was called more than once; ignoring the extra call");
                    return;
                }
                if (!Application.isPlaying)
                {
                    Debug.LogWarning(SdkLogger.Prefix + "Initialize only works in Play Mode or a build");
                    return;
                }

                runner = SdkRunner.Create();
                var log = new SdkLogger();
                log.Logged += (level, message) => OnLog?.Invoke(level, message);
                var clock = new RealClock();
                var storageDir = StorageDirectoryOverride ?? Path.Combine(Application.persistentDataPath, "GameSdk");
                core = new SdkCore(new UnityWebRequestTransport(runner), new FileStorage(storageDir, log), clock,
                    new AdOverlay(runner.transform, clock), log);

                core.StatusChanged += s => OnStatusChanged?.Invoke(s);
                core.AdLoaded += a => OnAdLoaded?.Invoke(a);
                core.AdShown += a => OnAdShown?.Invoke(a);
                core.AdClicked += a => OnAdClicked?.Invoke(a);
                core.AdClosed += a => OnAdClosed?.Invoke(a);
                core.AdFailed += (p, e) => OnAdFailed?.Invoke(p, e);
                core.RewardGrantRequested += g => OnRewardGrantRequested?.Invoke(g);
                core.Error += e => OnError?.Invoke(e);
                core.OfferwallOpened += () => OnOfferwallOpened?.Invoke();
                core.OfferwallClosed += () => OnOfferwallClosed?.Invoke();
                core.OfferwallFailed += e => OnOfferwallFailed?.Invoke(e);

                runner.Ticked = () => Guard(() => core?.Tick(), "Tick");
                runner.Paused = paused => Guard(() => core?.OnPause(paused), "OnPause");
                runner.Focused = focused => Guard(() => core?.OnFocus(focused), "OnFocus");
                runner.Quitting = () => Guard(() => { core?.Events.Save(); core?.Rewards.Save(); }, "Quit");

                core.Start(config ?? GameSdkConfig.FromSettings());
            }
            catch (Exception e)
            {
                Debug.LogError(SdkLogger.Prefix + "Initialize failed: " + e);
            }
        }

        /// <summary>True when an ad for this placement is downloaded and can be shown right now.</summary>
        public static bool IsAdReady(AdPlacement placement)
        {
            try
            {
                return core != null && core.IsAdReady(placement);
            }
            catch (Exception e)
            {
                Report(e);
                return false;
            }
        }

        /// <summary>Starts loading an ad in the background. Interstitial and rewarded preload automatically.</summary>
        public static void LoadAd(AdPlacement placement) => Run(c => c.LoadAd(placement), placement);

        /// <summary>Shows a banner inside <paramref name="slot"/> (stretched to fill it). Banners rotate automatically.</summary>
        public static void ShowBanner(RectTransform slot) => Run(c => c.ShowBanner(slot), AdPlacement.Banner);

        public static void HideBanner() => Run(c => c.HideBanner());

        public static void ShowInterstitial() => Run(c => c.ShowFullscreen(AdPlacement.Interstitial, null), AdPlacement.Interstitial);

        /// <param name="rewardContext">Optional label for analytics, for example "double_points" or "revive".</param>
        public static void ShowRewarded(string rewardContext = null) =>
            Run(c => c.ShowFullscreen(AdPlacement.Rewarded, rewardContext), AdPlacement.Rewarded);

        /// <summary>Records a custom analytics event. Values should be strings, numbers or booleans.</summary>
        /// <summary>True when the SDK is ready and the server has the offer wall switched on.</summary>
        public static bool IsOfferwallAvailable
        {
            get
            {
                try
                {
                    return core != null && core.IsOfferwallAvailable;
                }
                catch (Exception e)
                {
                    Report(e);
                    return false;
                }
            }
        }

        /// <summary>
        /// Opens the full-page offer wall: two or three other games, each with goals (for example "Reach level 10")
        /// that pay rewards in your game. <paramref name="context"/> is a free label for analytics.
        /// </summary>
        public static void ShowOfferwall(string context = null) => Run(c => c.ShowOfferwall(context));

        public static void TrackEvent(string name, IDictionary<string, object> props = null) => Run(c => c.TrackEvent(name, props));

        /// <summary>Tells the SDK the game has credited this grant, so it stops being re-delivered.</summary>
        public static void AcknowledgeGrant(string grantId) => Run(c => c.AcknowledgeGrant(grantId));

        /// <summary>Stops the SDK and removes its objects. Queued events and rewards are kept on disk for next time.</summary>
        public static void Shutdown()
        {
            try
            {
                core?.Shutdown();
                if (runner != null) UnityEngine.Object.Destroy(runner.gameObject);
            }
            catch (Exception e)
            {
                Debug.LogError(SdkLogger.Prefix + "Shutdown failed: " + e);
            }
            finally
            {
                core = null;
                runner = null;
            }
        }

        private static void Run(Action<SdkCore> action, AdPlacement? placement = null, [CallerMemberName] string operation = null)
        {
            try
            {
                if (core == null)
                {
                    Debug.LogWarning($"{SdkLogger.Prefix}{operation} called before Initialize");
                    if (placement.HasValue)
                        OnAdFailed?.Invoke(placement.Value, new SdkError(SdkErrorCode.NotInitialized, "Call GameSdk.Initialize first"));
                    return;
                }
                action(core);
            }
            catch (Exception e)
            {
                Report(e, operation);
            }
        }

        private static void Guard(Action action, string operation)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Report(e, operation);
            }
        }

        private static void Report(Exception e, [CallerMemberName] string operation = null)
        {
            try
            {
                if (core != null) core.ReportInternal(operation, e);
                else Debug.LogError($"{SdkLogger.Prefix}Internal error in {operation}: {e}");
            }
            catch
            {
                // Never let error reporting itself escape into the game.
            }
        }

        // Supports "Enter Play Mode without domain reload": static state must not leak between sessions.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            core = null;
            runner = null;
            OnStatusChanged = null;
            OnAdLoaded = OnAdShown = OnAdClicked = OnAdClosed = null;
            OnAdFailed = null;
            OnRewardGrantRequested = null;
            OnOfferwallOpened = OnOfferwallClosed = null;
            OnOfferwallFailed = null;
            OnError = null;
            OnLog = null;
        }
    }
}
