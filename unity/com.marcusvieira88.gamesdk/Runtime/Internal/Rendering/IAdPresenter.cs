using System;
using UnityEngine;

namespace Marcusvieira88.GameAds.Internal
{
    internal sealed class PresenterCallbacks
    {
        public Action Shown;
        public Action Clicked;
        /// <summary>The countdown finished (the ad was watched to the end).</summary>
        public Action Completed;
        public Action Closed;
    }

    /// <summary>Draws ads. The real one builds uGUI; tests use a fake that fires the callbacks directly.</summary>
    internal interface IAdPresenter
    {
        bool IsShowingFullscreen { get; }
        void ShowFullscreen(LoadedAd ad, PresenterCallbacks callbacks);
        void ShowBanner(RectTransform slot, LoadedAd ad, PresenterCallbacks callbacks);
        void HideBanner();
        void Tick(double now);
        void Dispose();
    }
}
