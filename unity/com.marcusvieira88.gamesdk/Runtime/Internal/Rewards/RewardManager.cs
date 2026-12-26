using System;
using System.Collections.Generic;
using System.Linq;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// Turns completed rewarded ads into grants the game can credit, and makes delivery survive crashes:
    /// <list type="number">
    /// <item>A completed impression is queued for claiming (persisted), and claimed after its events are sent.</item>
    /// <item>The grant is raised to the game, which credits it and acknowledges it.</item>
    /// <item>Acks are queued (persisted) and sent; unacknowledged grants come back from /rewards/pending.</item>
    /// </list>
    /// Each grant is raised at most once per session; a grant that was raised but never acknowledged is raised again
    /// after a restart. That is the at-least-once contract, so the game de-duplicates by grant id.
    /// </summary>
    internal sealed class RewardManager
    {
        public const int MaxClaimAttempts = 6;
        public const int RememberAcked = 128;
        private const string StorageKey = "rewards";

        private readonly List<string> claims = new List<string>();
        private readonly Dictionary<string, int> claimAttempts = new Dictionary<string, int>();
        private readonly List<string> acksToSend = new List<string>();
        private readonly List<string> acked = new List<string>();
        private readonly HashSet<string> raisedThisSession = new HashSet<string>();
        private readonly Queue<RewardGrant> toRaise = new Queue<RewardGrant>();

        private readonly ApiClient api;
        private readonly EventQueue events;
        private readonly IStorage storage;
        private readonly IClock clock;
        private readonly SdkLogger log;

        private bool claimBusy, ackBusy, pollBusy;
        private double nextClaimAt, nextAckAt, nextPollAt;
        private int ackFailures, pollFailures;

        public RewardManager(ApiClient api, EventQueue events, IStorage storage, IClock clock, SdkLogger log)
        {
            this.api = api;
            this.events = events;
            this.storage = storage;
            this.clock = clock;
            this.log = log;
        }

        public event Action<RewardGrant> GrantRequested;

        public bool Active { get; set; }
        public float PollIntervalSec { get; set; } = 30;

        /// <summary>Grants are held back while this returns false (for example while an ad is still on screen).</summary>
        public Func<bool> CanRaise { get; set; } = () => true;

        public int PendingClaims => claims.Count;
        public int PendingAcks => acksToSend.Count;

        public void Restore()
        {
            if (!Json.TryParseObject(storage.Read(StorageKey), out var saved)) return;
            AddStrings(saved.Arr("claims"), claims);
            AddStrings(saved.Arr("acksToSend"), acksToSend);
            AddStrings(saved.Arr("acked"), acked);
        }

        public void QueueClaim(string impressionId)
        {
            if (string.IsNullOrEmpty(impressionId) || claims.Contains(impressionId)) return;
            claims.Add(impressionId);
            nextClaimAt = clock.Now;
            Save();
        }

        public void Acknowledge(string grantId)
        {
            if (string.IsNullOrEmpty(grantId) || acksToSend.Contains(grantId) || acked.Contains(grantId)) return;
            acksToSend.Add(grantId);
            nextAckAt = clock.Now;
            Save();
        }

        /// <summary>Ask the server for unacknowledged grants on the next tick (on start and when the app resumes).</summary>
        public void PollSoon() => nextPollAt = clock.Now;

        public void Tick()
        {
            while (toRaise.Count > 0 && CanRaise())
            {
                var grant = toRaise.Dequeue();
                log.Info($"Reward granted: {grant.Label ?? grant.Amount + " " + grant.RewardType} ({grant.Id})");
                GrantRequested?.Invoke(grant);
            }

            if (!Active) return;
            var now = clock.Now;
            if (!claimBusy && claims.Count > 0 && now >= nextClaimAt) ClaimNext();
            if (!ackBusy && acksToSend.Count > 0 && now >= nextAckAt) SendAcks();
            if (!pollBusy && now >= nextPollAt) Poll();
        }

        public void Save()
        {
            storage.Write(StorageKey, Json.Serialize(new Dictionary<string, object>
            {
                ["claims"] = claims,
                ["acksToSend"] = acksToSend,
                ["acked"] = acked,
            }));
        }

        private void ClaimNext()
        {
            claimBusy = true;
            var impressionId = claims[0];
            // The server only grants once it has seen the 'complete' event, so push events out first.
            events.FlushNow(_ => api.ClaimReward(impressionId, response =>
            {
                claimBusy = false;
                if (response.Ok && Json.TryParseObject(response.Body, out var body))
                {
                    RemoveClaim(impressionId);
                    nextClaimAt = clock.Now;
                    Offer(Grants.FromJson(body));
                    return;
                }
                if (response.Status == 404 || response.Status == 400)
                {
                    log.Warn($"Reward for {impressionId} cannot be claimed ({response.Status}); dropping it");
                    RemoveClaim(impressionId);
                    return;
                }

                // 409 (events not ingested yet / expired), network errors and 5xx: retry a few times with backoff.
                claimAttempts.TryGetValue(impressionId, out var attempts);
                claimAttempts[impressionId] = ++attempts;
                if (attempts >= MaxClaimAttempts && !response.IsNetworkError)
                {
                    log.Warn($"Giving up on reward for {impressionId}: {Errors.FromResponse(response, "claim").Message}");
                    RemoveClaim(impressionId);
                    return;
                }
                var delay = Math.Min(60, 2 * Math.Pow(2, attempts - 1));
                nextClaimAt = clock.Now + delay;
                log.Verbose($"Claim for {impressionId} failed ({response.Status}); retrying in {delay:0}s");
            }));
        }

        private void SendAcks()
        {
            ackBusy = true;
            var batch = acksToSend.ToList();
            api.AcknowledgeRewards(batch, response =>
            {
                ackBusy = false;
                if (response.Ok || response.Status == 400)
                {
                    foreach (var id in batch)
                    {
                        acksToSend.Remove(id);
                        if (!acked.Contains(id)) acked.Add(id);
                    }
                    if (acked.Count > RememberAcked) acked.RemoveRange(0, acked.Count - RememberAcked);
                    ackFailures = 0;
                    Save();
                    return;
                }
                ackFailures++;
                nextAckAt = clock.Now + Math.Min(60, 2 * Math.Pow(2, ackFailures - 1));
            });
        }

        private void Poll()
        {
            pollBusy = true;
            api.PendingRewards(response =>
            {
                pollBusy = false;
                if (response.Ok && Json.TryParseArray(response.Body, out var list))
                {
                    pollFailures = 0;
                    nextPollAt = clock.Now + PollIntervalSec;
                    foreach (var item in list)
                        if (item is Dictionary<string, object> g) Offer(Grants.FromJson(g));
                    return;
                }
                pollFailures++;
                nextPollAt = clock.Now + Math.Min(PollIntervalSec * 4, PollIntervalSec * pollFailures);
            });
        }

        private void Offer(RewardGrant grant)
        {
            if (string.IsNullOrEmpty(grant.Id)) return;
            if (acked.Contains(grant.Id) || acksToSend.Contains(grant.Id))
            {
                // The game already credited it; the server just hasn't seen our ack yet (or it was lost).
                if (!acksToSend.Contains(grant.Id))
                {
                    acked.Remove(grant.Id);
                    acksToSend.Add(grant.Id);
                    nextAckAt = clock.Now;
                    Save();
                }
                return;
            }
            if (!raisedThisSession.Add(grant.Id)) return;
            toRaise.Enqueue(grant);
        }

        private void RemoveClaim(string impressionId)
        {
            claims.Remove(impressionId);
            claimAttempts.Remove(impressionId);
            Save();
        }

        private static void AddStrings(List<object> source, List<string> target)
        {
            if (source == null) return;
            foreach (var item in source)
                if (item is string s && !target.Contains(s)) target.Add(s);
        }
    }
}
