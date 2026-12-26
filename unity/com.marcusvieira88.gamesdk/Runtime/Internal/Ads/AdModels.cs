using System;
using System.Collections.Generic;
using UnityEngine;

namespace Marcusvieira88.GameAds.Internal
{
    internal sealed class AdData
    {
        public AdPlacement Placement;
        public string ImpressionId;
        public string AdId;
        public string CampaignId;
        public string Advertiser;
        public string Title;
        public string Body;
        public string Cta;
        public string ImageUrl;
        public string ClickUrl;
        public float DurationSec;
        public RewardInfo Reward;
        public DateTime ExpiresAtUtc;

        public static AdData FromJson(Dictionary<string, object> d, AdPlacement placement)
        {
            var reward = d.Obj("reward");
            return new AdData
            {
                Placement = placement,
                ImpressionId = d.Str("impressionId"),
                AdId = d.Str("adId"),
                CampaignId = d.Str("campaignId"),
                Advertiser = d.Str("advertiser", ""),
                Title = d.Str("title", ""),
                Body = d.Str("body", ""),
                Cta = d.Str("cta", "Learn more"),
                ImageUrl = d.Str("imageUrl"),
                ClickUrl = d.Str("clickUrl"),
                DurationSec = (float)d.Num("durationSec"),
                Reward = reward == null ? null : new RewardInfo(reward.Str("type"), reward.Int("amount"), reward.Str("label")),
                ExpiresAtUtc = d.Date("expiresAt") ?? DateTime.UtcNow.AddMinutes(30),
            };
        }

        public AdInfo ToInfo() => new AdInfo(Placement, AdId, ImpressionId, CampaignId, Advertiser, Title, Reward);
    }

    /// <summary>An ad whose creative is downloaded and ready to display. Owns its texture.</summary>
    internal sealed class LoadedAd : IDisposable
    {
        public LoadedAd(AdData data, Texture2D texture)
        {
            Data = data;
            Texture = texture;
        }

        public AdData Data { get; }
        public Texture2D Texture { get; private set; }

        public void Dispose()
        {
            UnityObjects.Destroy(Texture);
            Texture = null;
        }
    }

    internal sealed class PlacementConfig
    {
        public bool Enabled = true;
        public float IntervalSec;
    }

    /// <summary>Server-driven settings returned by /v1/init. Lets operators tune or switch off the SDK without a game update.</summary>
    internal sealed class RemoteConfig
    {
        public bool Enabled = true;
        public string DisabledReason;
        public float RewardPollIntervalSec = 30;
        public float EventFlushIntervalSec = 10;
        public int EventBatchSize = 20;
        /// <summary>The full-page offer wall. Off when the server doesn't mention it (older servers).</summary>
        public bool OfferwallEnabled;
        public readonly Dictionary<AdPlacement, PlacementConfig> Placements = new Dictionary<AdPlacement, PlacementConfig>
        {
            [AdPlacement.Banner] = new PlacementConfig { IntervalSec = 30 },
            [AdPlacement.Interstitial] = new PlacementConfig { IntervalSec = 90 },
            [AdPlacement.Rewarded] = new PlacementConfig { IntervalSec = 0 },
        };

        public PlacementConfig For(AdPlacement p) =>
            Placements.TryGetValue(p, out var c) ? c : new PlacementConfig { Enabled = false };

        public static RemoteConfig FromJson(Dictionary<string, object> d)
        {
            var config = new RemoteConfig();
            if (d == null) return config;
            config.Enabled = d.Bool("enabled", true);
            config.DisabledReason = d.Str("disabledReason");
            config.RewardPollIntervalSec = Mathf.Max(5, (float)d.Num("rewardPollIntervalSec", 30));
            config.EventFlushIntervalSec = Mathf.Max(1, (float)d.Num("eventFlushIntervalSec", 10));
            config.EventBatchSize = Mathf.Clamp(d.Int("eventBatchSize", 20), 1, 100);
            config.OfferwallEnabled = d.Obj("offerwall")?.Bool("enabled") ?? false;
            var placements = d.Obj("placements");
            foreach (AdPlacement p in Enum.GetValues(typeof(AdPlacement)))
            {
                var pc = placements.Obj(ApiClient.PlacementName(p));
                if (pc == null) continue;
                config.Placements[p] = new PlacementConfig
                {
                    Enabled = pc.Bool("enabled", true),
                    IntervalSec = Mathf.Max(0, (float)pc.Num("intervalSec")),
                };
            }
            return config;
        }
    }

    internal static class Grants
    {
        public static RewardGrant FromJson(Dictionary<string, object> d) =>
            new RewardGrant(d.Str("id"), d.Str("impressionId"), d.Str("rewardType"), d.Int("amount"), d.Str("label"),
                d.Date("createdAt") ?? DateTime.UtcNow);
    }

    internal static class Errors
    {
        public static SdkError FromResponse(HttpResponse r, string what)
        {
            if (r.IsNetworkError) return new SdkError(SdkErrorCode.Network, $"{what}: {r.Error ?? "network unavailable"}");
            if (r.Status == 401) return new SdkError(SdkErrorCode.Unauthorized, $"{what}: unauthorized", r.Status);
            var message = Json.TryParseObject(r.Body, out var body) ? MessageOf(body) : r.Error;
            return new SdkError(SdkErrorCode.Server, $"{what}: {message ?? "server error"}", r.Status);
        }

        private static string MessageOf(Dictionary<string, object> body)
        {
            var single = body.Str("message");
            if (single != null) return single;
            var many = body.Arr("message");
            return many == null ? null : string.Join("; ", many);
        }
    }

    /// <summary>Client-side minimum gap between full-screen ads, using the interval from remote config.</summary>
    internal sealed class FrequencyCapper
    {
        private readonly Dictionary<AdPlacement, double> lastShown = new Dictionary<AdPlacement, double>();

        public void MarkShown(AdPlacement p, double now) => lastShown[p] = now;

        public double SecondsUntilAllowed(AdPlacement p, float intervalSec, double now) =>
            lastShown.TryGetValue(p, out var t) ? Math.Max(0, t + intervalSec - now) : 0;

        public bool CanShow(AdPlacement p, float intervalSec, double now) => SecondsUntilAllowed(p, intervalSec, now) <= 0;
    }
}
