using System;
using System.Collections.Concurrent;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Marcusvieira88.GameAds.Internal
{
    internal interface IClock
    {
        /// <summary>Monotonic seconds; unaffected by Time.timeScale or the wall clock.</summary>
        double Now { get; }
        DateTime UtcNow { get; }
    }

    internal sealed class RealClock : IClock
    {
        public double Now => Time.realtimeSinceStartupAsDouble;
        public DateTime UtcNow => DateTime.UtcNow;
    }

    /// <summary>
    /// Queues callbacks and runs them on the next Update. Every public SDK event goes through here, so host
    /// handlers always run on the main thread and never re-enter the SDK in the middle of one of its own calls.
    /// </summary>
    internal sealed class MainThreadDispatcher
    {
        private readonly ConcurrentQueue<Action> queue = new ConcurrentQueue<Action>();
        private readonly SdkLogger log;

        public MainThreadDispatcher(SdkLogger log) => this.log = log;

        public int Pending => queue.Count;

        public void Post(Action action) => queue.Enqueue(action);

        public void Drain()
        {
            // Only run what was queued before this call; work queued by handlers waits for the next frame.
            var count = queue.Count;
            while (count-- > 0 && queue.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    log.Error($"A game event handler threw: {e}");
                }
            }
        }
    }

    internal static class UnityObjects
    {
        public static void Destroy(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }
    }

    /// <summary>Hidden, scene-independent MonoBehaviour that gives the SDK coroutines and a per-frame tick.</summary>
    [AddComponentMenu("")]
    internal sealed class SdkRunner : MonoBehaviour
    {
        public Action Ticked;
        public Action<bool> Paused;
        public Action<bool> Focused;
        public Action Quitting;

        public static SdkRunner Create()
        {
            var go = new GameObject("[GameSdk]");
            DontDestroyOnLoad(go);
            return go.AddComponent<SdkRunner>();
        }

        private void Update() => Ticked?.Invoke();
        private void OnApplicationPause(bool paused) => Paused?.Invoke(paused);
        // Desktop games lose focus (not pause) when the player switches to the browser and back.
        private void OnApplicationFocus(bool focused) => Focused?.Invoke(focused);
        private void OnApplicationQuit() => Quitting?.Invoke();
    }
}
