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
        /// <summary>True while a full-screen ad or the offer wall is on screen.</summary>
        bool IsShowingFullscreen { get; }
        bool IsShowingOfferwall { get; }
        void ShowFullscreen(LoadedAd ad, PresenterCallbacks callbacks);
        void ShowBanner(RectTransform slot, LoadedAd ad, PresenterCallbacks callbacks);
        void HideBanner();

        /// <summary>Opens the full-page offer wall (empty until <see cref="SetOffers"/> or a state is set).</summary>
        void ShowOfferwall(OfferwallCallbacks callbacks);
        void SetOfferwallLoading();
        void SetOfferwallError(string message);
        void SetOffers(OfferWallData wall);
        void CloseOfferwall();
        void Tick(double now);
        void Dispose();
    }
}
