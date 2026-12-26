using System;

namespace Marcusvieira88.GameAds
{
    /// <summary>Where an ad is shown.</summary>
    public enum AdPlacement
    {
        /// <summary>A small strip rendered inside a RectTransform that the game provides.</summary>
        Banner,
        /// <summary>Full screen; closable after a short countdown.</summary>
        Interstitial,
        /// <summary>Full screen, opt-in; watching to the end earns a reward.</summary>
        Rewarded,
    }

    public enum SdkLogLevel { Verbose = 0, Info = 1, Warning = 2, Error = 3, None = 4 }

    public enum SdkEnvironment
    {
        /// <summary>The local API on this machine (http://localhost:3000 unless overridden).</summary>
        Development,
        /// <summary>A deployed API; <see cref="GameSdkConfig.BaseUrl"/> is required.</summary>
        Production,
    }

    public enum SdkState { NotInitialized, Initializing, Ready, Disabled, Error }

    /// <summary>Current lifecycle state, plus a machine-readable reason for Disabled or Error.</summary>
    public sealed class SdkStatus
    {
        internal static readonly SdkStatus NotInitialized = new SdkStatus(SdkState.NotInitialized);

        internal SdkStatus(SdkState state, string reason = null)
        {
            State = state;
            Reason = reason;
        }

        public SdkState State { get; }

        /// <summary>For example "invalid_app_key", "sdk_outdated" or "maintenance". Null when not applicable.</summary>
        public string Reason { get; }

        public bool IsReady => State == SdkState.Ready;

        public override string ToString() => string.IsNullOrEmpty(Reason) ? State.ToString() : $"{State} ({Reason})";
    }

    public enum SdkErrorCode
    {
        NotInitialized,
        NotReady,
        NoFill,
        AlreadyShowing,
        FrequencyCapped,
        PlacementDisabled,
        InvalidArgument,
        InvalidConfig,
        Network,
        Server,
        Unauthorized,
        Disabled,
        Internal,
    }

    public sealed class SdkError
    {
        internal SdkError(SdkErrorCode code, string message, long httpStatus = 0)
        {
            Code = code;
            Message = message;
            HttpStatus = httpStatus;
        }

        public SdkErrorCode Code { get; }
        public string Message { get; }

        /// <summary>HTTP status when the error came from the API, otherwise 0.</summary>
        public long HttpStatus { get; }

        public override string ToString() =>
            HttpStatus > 0 ? $"{Code}: {Message} (HTTP {HttpStatus})" : $"{Code}: {Message}";
    }

    /// <summary>What a rewarded ad pays out, as configured on the campaign.</summary>
    public sealed class RewardInfo
    {
        internal RewardInfo(string type, int amount, string label)
        {
            Type = type;
            Amount = amount;
            Label = label;
        }

        /// <summary>Game-defined reward type, for example "points", "boost_2x" or "treat".</summary>
        public string Type { get; }
        public int Amount { get; }

        /// <summary>Human-readable text such as "+250 points".</summary>
        public string Label { get; }

        public override string ToString() => Label ?? $"{Amount} {Type}";
    }

    /// <summary>Describes a loaded or displayed ad. Raised with the OnAd* events.</summary>
    public sealed class AdInfo
    {
        internal AdInfo(AdPlacement placement, string adId, string impressionId, string campaignId,
            string advertiser, string title, RewardInfo reward)
        {
            Placement = placement;
            AdId = adId;
            ImpressionId = impressionId;
            CampaignId = campaignId;
            Advertiser = advertiser;
            Title = title;
            Reward = reward;
        }

        public AdPlacement Placement { get; }
        public string AdId { get; }
        public string ImpressionId { get; }
        public string CampaignId { get; }
        public string Advertiser { get; }
        public string Title { get; }

        /// <summary>Only set for rewarded ads.</summary>
        public RewardInfo Reward { get; }

        public override string ToString() => $"{Placement} '{Title}' by {Advertiser}";
    }

    /// <summary>
    /// A reward the server granted. Delivered at least once: de-duplicate by <see cref="Id"/>,
    /// credit the player, then call <see cref="GameSdk.AcknowledgeGrant"/>.
    /// </summary>
    public sealed class RewardGrant
    {
        internal RewardGrant(string id, string impressionId, string rewardType, int amount, string label, DateTime createdAtUtc)
        {
            Id = id;
            ImpressionId = impressionId;
            RewardType = rewardType;
            Amount = amount;
            Label = label;
            CreatedAtUtc = createdAtUtc;
        }

        public string Id { get; }
        public string ImpressionId { get; }
        public string RewardType { get; }
        public int Amount { get; }
        public string Label { get; }
        public DateTime CreatedAtUtc { get; }

        public override string ToString() => $"grant {Id}: {Amount} {RewardType}";
    }
}
