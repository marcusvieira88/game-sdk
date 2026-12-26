using System;
using System.Collections.Generic;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// Buffers tracking events and sends them in batches. Every event gets a client-side id, so a batch can be
    /// retried as often as needed: the server ignores ids it has already seen. The queue is persisted after
    /// every change, so events survive crashes and offline sessions.
    /// </summary>
    internal sealed class EventQueue
    {
        public const int MaxQueued = 500;
        public const int MaxBatch = 100;
        private const string StorageKey = "events";

        private readonly List<Dictionary<string, object>> queue = new List<Dictionary<string, object>>();
        private readonly List<Action<bool>> flushWaiters = new List<Action<bool>>();
        private readonly ApiClient api;
        private readonly IStorage storage;
        private readonly IClock clock;
        private readonly SdkLogger log;
        private int inFlight;
        private int failures;
        private double nextFlushAt;

        public EventQueue(ApiClient api, IStorage storage, IClock clock, SdkLogger log)
        {
            this.api = api;
            this.storage = storage;
            this.clock = clock;
            this.log = log;
        }

        public float FlushIntervalSec { get; set; } = 10;
        public int BatchSize { get; set; } = 20;
        public int Count => queue.Count;
        public bool IsFlushing => inFlight > 0;

        /// <summary>Sending only happens while there is a session.</summary>
        public bool Active { get; set; }

        public void Restore()
        {
            if (!Json.TryParseArray(storage.Read(StorageKey), out var saved)) return;
            foreach (var item in saved)
                if (item is Dictionary<string, object> e && e.Str("eventId") != null) queue.Add(e);
            if (queue.Count > 0) log.Verbose($"Restored {queue.Count} unsent events");
        }

        public void Track(string type, string impressionId = null, string name = null, IDictionary<string, object> props = null)
        {
            var e = new Dictionary<string, object>
            {
                ["eventId"] = Guid.NewGuid().ToString("N"),
                ["type"] = type,
                ["ts"] = clock.UtcNow,
            };
            if (impressionId != null) e["impressionId"] = impressionId;
            if (name != null) e["name"] = name;
            if (props != null && props.Count > 0) e["props"] = new Dictionary<string, object>(props);
            queue.Add(e);

            // Bound memory and disk: drop the oldest events that are not part of the in-flight batch.
            while (queue.Count > MaxQueued && queue.Count > inFlight) queue.RemoveAt(inFlight);

            Save();
            // The first event into an idle queue opens a batching window; a full batch goes out right away.
            if (queue.Count == 1 && inFlight == 0 && failures == 0) nextFlushAt = Math.Max(nextFlushAt, clock.Now + FlushIntervalSec);
            if (queue.Count - inFlight >= BatchSize) nextFlushAt = Math.Min(nextFlushAt, clock.Now);
        }

        /// <summary>Send as soon as possible; the callback reports whether the queue was drained up to this point.</summary>
        public void FlushNow(Action<bool> done = null)
        {
            if (queue.Count == 0 && inFlight == 0)
            {
                done?.Invoke(true);
                return;
            }
            if (done != null) flushWaiters.Add(done);
            if (failures == 0) nextFlushAt = clock.Now;
        }

        public void Tick()
        {
            if (!Active || inFlight > 0 || queue.Count == 0 || clock.Now < nextFlushAt) return;
            Send();
        }

        public void Save() => storage.Write(StorageKey, Json.Serialize(queue));

        private void Send()
        {
            var batch = queue.GetRange(0, Math.Min(MaxBatch, queue.Count));
            inFlight = batch.Count;
            api.PostEvents(batch, response =>
            {
                var sent = inFlight;
                inFlight = 0;
                // 400 means the batch itself is malformed: retrying would never succeed, so drop it.
                if (response.Ok || response.Status == 400)
                {
                    if (!response.Ok) log.Warn($"Server rejected {sent} events as invalid; dropping them");
                    else log.Verbose($"Sent {sent} events: {response.Body}");
                    queue.RemoveRange(0, Math.Min(sent, queue.Count));
                    failures = 0;
                    nextFlushAt = queue.Count >= BatchSize ? clock.Now : clock.Now + FlushIntervalSec;
                    Save();
                    if (queue.Count == 0) NotifyWaiters(true);
                    return;
                }

                failures++;
                var delay = Math.Min(60, 2 * Math.Pow(2, failures - 1));
                nextFlushAt = clock.Now + delay;
                log.Verbose($"Sending events failed ({response.Status} {response.Error}); retrying in {delay:0}s");
                NotifyWaiters(false);
            });
        }

        private void NotifyWaiters(bool ok)
        {
            if (flushWaiters.Count == 0) return;
            var waiters = flushWaiters.ToArray();
            flushWaiters.Clear();
            foreach (var w in waiters) w(ok);
        }
    }
}
