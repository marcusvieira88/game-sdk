using System.Collections.Generic;
using UnityEngine;

namespace Marcusvieira88.GameAds.Internal
{
    internal sealed class OfferStepData
    {
        public string Id;
        public string Title;
        public int Amount;
        public bool Done;
    }

    /// <summary>One "play this game, reach these goals, earn rewards" offer.</summary>
    internal sealed class OfferData
    {
        public string Id;
        public string Advertiser;
        public string Game;
        public string Tagline;
        public string IconUrl;
        public string HeroUrl;
        public Color Accent;
        public string RewardType;
        public string RewardUnit;
        public int TotalAmount;
        public int EarnedAmount;
        public bool InProgress;
        public readonly List<OfferStepData> Steps = new List<OfferStepData>();

        /// <summary>Downloaded artwork (null if the download failed: the card still renders).</summary>
        public Texture2D Icon;
        public Texture2D Hero;

        public bool IsComplete => Steps.Count > 0 && Steps.TrueForAll(s => s.Done);

        public static OfferData FromJson(Dictionary<string, object> d)
        {
            var offer = new OfferData
            {
                Id = d.Str("id"),
                Advertiser = d.Str("advertiser", ""),
                Game = d.Str("game", ""),
                Tagline = d.Str("tagline", ""),
                IconUrl = d.Str("iconUrl"),
                HeroUrl = d.Str("heroUrl"),
                Accent = ParseColor(d.Str("accentColor"), new Color(0.20f, 0.47f, 0.98f)),
                RewardType = d.Str("rewardType", ""),
                RewardUnit = d.Str("rewardUnit", d.Str("rewardType", "")),
                TotalAmount = d.Int("totalAmount"),
                EarnedAmount = d.Int("earnedAmount"),
                InProgress = d.Str("status") == "in_progress",
            };
            foreach (var item in d.Arr("steps") ?? new List<object>())
            {
                if (!(item is Dictionary<string, object> s)) continue;
                offer.Steps.Add(new OfferStepData { Id = s.Str("id"), Title = s.Str("title", ""), Amount = s.Int("amount"), Done = s.Bool("done") });
            }
            return offer;
        }

        private static Color ParseColor(string hex, Color fallback) =>
            !string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;
    }

    internal sealed class OfferWallData
    {
        public string Title;
        public string Subtitle;
        public readonly List<OfferData> Offers = new List<OfferData>();

        public static OfferWallData FromJson(Dictionary<string, object> d)
        {
            var wall = new OfferWallData
            {
                Title = d.Str("title", "Play games, earn rewards"),
                Subtitle = d.Str("subtitle", ""),
            };
            foreach (var item in d.Arr("offers") ?? new List<object>())
                if (item is Dictionary<string, object> o && !string.IsNullOrEmpty(o.Str("id")))
                    wall.Offers.Add(OfferData.FromJson(o));
            return wall;
        }
    }

    internal sealed class OfferwallCallbacks
    {
        /// <summary>The player tapped Play on an offer (its id).</summary>
        public System.Action<string> Start;
        public System.Action Retry;
        public System.Action Closed;
    }
}
