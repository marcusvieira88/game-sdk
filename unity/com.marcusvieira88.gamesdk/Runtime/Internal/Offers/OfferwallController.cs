using System;
using System.Collections.Generic;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// The full-page offer wall: loads the offers and their artwork, lets the player start one (which opens the
    /// advertiser's store link), and refreshes when the player comes back so finished goals show up.
    /// Rewards for reached goals arrive through the normal grant pipeline (<see cref="RewardManager"/>).
    /// </summary>
    internal sealed class OfferwallController
    {
        private readonly ApiClient api;
        private readonly ITransport transport;
        private readonly IAdPresenter presenter;
        private readonly EventQueue events;
        private readonly RewardManager rewards;
        private readonly SdkLogger log;
        private readonly Func<Action<string>> openUrl;

        private int generation;
        private bool loading;
        private OfferWallData shown;
        private string context;

        public OfferwallController(ApiClient api, ITransport transport, IAdPresenter presenter, EventQueue events,
            RewardManager rewards, SdkLogger log, Func<Action<string>> openUrl)
        {
            this.api = api;
            this.transport = transport;
            this.presenter = presenter;
            this.events = events;
            this.rewards = rewards;
            this.log = log;
            this.openUrl = openUrl;
        }

        public event Action Opened;
        public event Action Closed;
        public event Action<SdkError> Failed;

        public bool IsOpen { get; private set; }
        internal OfferWallData Shown => shown;

        public void Open(string placementContext)
        {
            IsOpen = true;
            context = placementContext;
            shown = null;
            presenter.ShowOfferwall(new OfferwallCallbacks { Start = StartOffer, Retry = () => Load(true), Closed = OnClosed });
            events.Track("custom", name: "offerwall_open", props: Props());
            Opened?.Invoke();
            Load(true);
        }

        /// <summary>Reload quietly (keeps the current cards on screen until the new ones are ready).</summary>
        public void Refresh()
        {
            if (IsOpen && !loading) Load(shown == null);
        }

        private void Load(bool showSpinner)
        {
            var gen = ++generation;
            loading = true;
            if (showSpinner) presenter.SetOfferwallLoading();
            api.GetOffers(response =>
            {
                if (gen != generation || !IsOpen) return;
                if (!response.Ok || !Json.TryParseObject(response.Body, out var body))
                {
                    loading = false;
                    var error = Errors.FromResponse(response, "Loading offers");
                    log.Warn(error.Message);
                    if (shown == null) presenter.SetOfferwallError("We couldn't load the offers. Check your connection and try again.");
                    Failed?.Invoke(error);
                    return;
                }

                var wall = OfferWallData.FromJson(body);
                if (wall.Offers.Count == 0)
                {
                    loading = false;
                    presenter.SetOfferwallError("No offers right now. Check back later!");
                    return;
                }
                DownloadArt(wall, () =>
                {
                    if (gen != generation || !IsOpen)
                    {
                        DestroyArt(wall);
                        return;
                    }
                    loading = false;
                    var previous = shown;
                    shown = wall;
                    presenter.SetOffers(wall);
                    if (previous != null) DestroyArt(previous);
                });
            });
        }

        private void DownloadArt(OfferWallData wall, Action done)
        {
            var pending = 1; // released after every download has been started
            void Finish()
            {
                if (--pending == 0) done();
            }
            foreach (var offer in wall.Offers)
            {
                var o = offer;
                if (!string.IsNullOrEmpty(o.IconUrl))
                {
                    pending++;
                    transport.DownloadTexture(o.IconUrl, (t, e) => { o.Icon = t; Finish(); });
                }
                if (!string.IsNullOrEmpty(o.HeroUrl))
                {
                    pending++;
                    transport.DownloadTexture(o.HeroUrl, (t, e) => { o.Hero = t; Finish(); });
                }
            }
            Finish();
        }

        private void StartOffer(string offerId)
        {
            var offer = shown?.Offers.Find(o => o.Id == offerId);
            if (offer == null || offer.IsComplete) return;
            var props = Props();
            props["offerId"] = offerId;
            events.Track("custom", name: "offer_click", props: props);
            events.FlushNow();
            api.StartOffer(offerId, response =>
            {
                if (response.Ok && Json.TryParseObject(response.Body, out var body) && !string.IsNullOrEmpty(body.Str("clickUrl")))
                {
                    if (!offer.InProgress)
                    {
                        offer.InProgress = true;
                        if (IsOpen && shown != null && shown.Offers.Contains(offer)) presenter.SetOffers(shown);
                    }
                    openUrl()(body.Str("clickUrl"));
                    return;
                }
                var error = Errors.FromResponse(response, "Starting offer");
                log.Warn(error.Message);
                Failed?.Invoke(error);
            });
        }

        private void OnClosed()
        {
            IsOpen = false;
            generation++;
            loading = false;
            if (shown != null) DestroyArt(shown);
            shown = null;
            events.Track("custom", name: "offerwall_close", props: Props());
            rewards.PollSoon();
            Closed?.Invoke();
        }

        /// <summary>Closes the page from code (shutdown, SDK disabled).</summary>
        public void Close()
        {
            if (IsOpen) presenter.CloseOfferwall();
        }

        private Dictionary<string, object> Props()
        {
            var props = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(context)) props["context"] = context;
            return props;
        }

        private static void DestroyArt(OfferWallData wall)
        {
            foreach (var o in wall.Offers)
            {
                UnityObjects.Destroy(o.Icon);
                UnityObjects.Destroy(o.Hero);
                o.Icon = o.Hero = null;
            }
        }
    }
}
