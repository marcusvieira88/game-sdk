using System;
using System.Collections.Generic;
using UnityEngine;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// Keeps at most one ready-to-show ad per placement. A placement that is "wanted" is (re)loaded automatically,
    /// with backoff after failures and a pause after no-fill. Expired ads are dropped before they can be shown.
    /// </summary>
    internal sealed class AdCache
    {
        public const double NoFillRetrySec = 30;
        public const double MaxBackoffSec = 120;

        private enum SlotState { Empty, Loading, Ready }

        private sealed class Slot
        {
            public SlotState State;
            public LoadedAd Ad;
            public double RetryAt;
            public int Failures;
            public bool Wanted;
        }

        private readonly Dictionary<AdPlacement, Slot> slots = new Dictionary<AdPlacement, Slot>();
        private readonly ApiClient api;
        private readonly ITransport transport;
        private readonly IClock clock;
        private readonly SdkLogger log;
        private int generation;

        public AdCache(ApiClient api, ITransport transport, IClock clock, SdkLogger log)
        {
            this.api = api;
            this.transport = transport;
            this.clock = clock;
            this.log = log;
            foreach (AdPlacement p in Enum.GetValues(typeof(AdPlacement))) slots[p] = new Slot();
        }

        public event Action<AdInfo> Loaded;
        public event Action<AdPlacement, SdkError> Failed;

        /// <summary>Loading only happens while active (the SDK is Ready).</summary>
        public bool Active { get; set; }

        public Func<AdPlacement, bool> IsEnabled { get; set; } = _ => true;

        public void Want(AdPlacement p)
        {
            var slot = slots[p];
            if (!slot.Wanted) slot.RetryAt = 0;
            slot.Wanted = true;
        }

        public bool IsLoading(AdPlacement p) => slots[p].State == SlotState.Loading;

        public bool IsReady(AdPlacement p)
        {
            var slot = slots[p];
            if (slot.State != SlotState.Ready) return false;
            if (!IsExpired(slot.Ad)) return true;
            log.Verbose($"{p} ad expired before it was shown; discarding");
            Discard(slot);
            return false;
        }

        /// <summary>Hands the ready ad to the caller (who now owns it) and starts loading the next one.</summary>
        public LoadedAd Take(AdPlacement p)
        {
            if (!IsReady(p)) return null;
            var slot = slots[p];
            var ad = slot.Ad;
            slot.Ad = null;
            slot.State = SlotState.Empty;
            slot.RetryAt = clock.Now;
            return ad;
        }

        public void Tick()
        {
            if (!Active) return;
            foreach (var pair in slots)
            {
                var slot = pair.Value;
                if (slot.State == SlotState.Ready && IsExpired(slot.Ad)) Discard(slot);
                if (slot.Wanted && slot.State == SlotState.Empty && clock.Now >= slot.RetryAt && IsEnabled(pair.Key))
                    Load(pair.Key, slot);
            }
        }

        /// <summary>Drops everything, including in-flight loads (their results are ignored).</summary>
        public void Clear()
        {
            generation++;
            foreach (var slot in slots.Values)
            {
                slot.Ad?.Dispose();
                slot.Ad = null;
                slot.State = SlotState.Empty;
                slot.Failures = 0;
                slot.RetryAt = 0;
            }
        }

        private void Load(AdPlacement p, Slot slot)
        {
            slot.State = SlotState.Loading;
            var gen = generation;
            log.Verbose($"Requesting {p} ad");
            api.GetAd(p, response =>
            {
                if (gen != generation) return;
                if (response.Status == 204)
                {
                    slot.State = SlotState.Empty;
                    slot.Failures = 0;
                    slot.RetryAt = clock.Now + NoFillRetrySec;
                    log.Verbose($"No fill for {p}; trying again in {NoFillRetrySec:0}s");
                    Failed?.Invoke(p, new SdkError(SdkErrorCode.NoFill, "No ad available right now", 204));
                    return;
                }
                if (!response.Ok || !Json.TryParseObject(response.Body, out var body))
                {
                    Fail(p, slot, Errors.FromResponse(response, $"Loading {p} ad"));
                    return;
                }

                var data = AdData.FromJson(body, p);
                transport.DownloadTexture(data.ImageUrl, (texture, error) =>
                {
                    if (gen != generation)
                    {
                        UnityObjects.Destroy(texture);
                        return;
                    }
                    if (texture == null)
                    {
                        Fail(p, slot, new SdkError(SdkErrorCode.Network, $"Creative download failed: {error}"));
                        return;
                    }
                    slot.Ad = new LoadedAd(data, texture);
                    slot.State = SlotState.Ready;
                    slot.Failures = 0;
                    log.Verbose($"{p} ad ready: {data.Title} ({data.Advertiser})");
                    Loaded?.Invoke(data.ToInfo());
                });
            });
        }

        private void Fail(AdPlacement p, Slot slot, SdkError error)
        {
            slot.State = SlotState.Empty;
            slot.Failures++;
            var delay = Math.Min(MaxBackoffSec, 5 * Math.Pow(2, slot.Failures - 1));
            slot.RetryAt = clock.Now + delay;
            log.Warn($"{error.Message}; retrying in {delay:0}s");
            Failed?.Invoke(p, error);
        }

        private void Discard(Slot slot)
        {
            slot.Ad?.Dispose();
            slot.Ad = null;
            slot.State = SlotState.Empty;
            slot.RetryAt = clock.Now;
        }

        // Leave a margin so an ad never expires while it is on screen.
        private bool IsExpired(LoadedAd ad) => ad != null && clock.UtcNow >= ad.Data.ExpiresAtUtc.AddSeconds(-60);
    }
}
