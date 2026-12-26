using UnityEngine;
using UnityEngine.UI;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// Renders full-screen ads on the SDK's own top-most canvas (never the game's), and banners inside a slot the
    /// game provides. Countdowns use real time, so they run even when the game sets Time.timeScale = 0.
    /// </summary>
    internal sealed class AdOverlay : IAdPresenter
    {
        private const int SortingOrder = 32000;
        private static readonly Vector2 Reference = new Vector2(1920, 1080);

        private readonly Transform owner;
        private readonly IClock clock;

        private Canvas canvas;
        private GameObject fullscreen;
        private PresenterCallbacks callbacks;
        private bool isRewarded;
        private bool completed;
        private double shownAt;
        private float duration;
        private string rewardLabel;
        private Button closeButton;
        private Text closeLabel;
        private Image progressFill;
        private Image rewardChip;
        private Text rewardText;

        private GameObject banner;
        private OfferwallView offerwall;
        private OfferwallCallbacks offerwallCallbacks;

        public AdOverlay(Transform owner, IClock clock)
        {
            this.owner = owner;
            this.clock = clock;
        }

        public bool IsShowingFullscreen => fullscreen != null || offerwall != null;
        public bool IsShowingOfferwall => offerwall != null;

        // ---------------------------------------------------------------- full screen

        public void ShowFullscreen(LoadedAd ad, PresenterCallbacks cb)
        {
            EnsureCanvas();
            UiKit.EnsureEventSystem();
            callbacks = cb;
            var data = ad.Data;
            isRewarded = data.Placement == AdPlacement.Rewarded;
            completed = false;
            duration = Mathf.Max(0, data.DurationSec);
            rewardLabel = data.Reward?.Label;
            shownAt = clock.Now;

            var root = UiKit.Rect(isRewarded ? "RewardedAd" : "InterstitialAd", canvas.transform).Stretch();
            fullscreen = root.gameObject;

            // Scrim blocks clicks from reaching the game underneath.
            UiKit.Panel(root, "Scrim", UiKit.Scrim, false).rectTransform.Stretch();

            var card = UiKit.Panel(root, "Card", Color.white).rectTransform.Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1040, 860));

            // Creative, clipped to rounded corners. Clicking it counts as a click, like the button.
            var media = UiKit.Panel(card, "Media", Color.white).rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0, -24), new Vector2(992, 496));
            media.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            var mediaButton = media.gameObject.AddComponent<Button>();
            mediaButton.transition = Selectable.Transition.None;
            mediaButton.onClick.AddListener(Click);
            var image = UiKit.Rect("Creative", media).Stretch().gameObject.AddComponent<RawImage>();
            image.texture = ad.Texture;
            image.raycastTarget = false;

            var badge = UiKit.Panel(media, "AdBadge", UiKit.Chip).rectTransform.Place(new Vector2(0, 1), new Vector2(18, -18), new Vector2(76, 44));
            UiKit.Label(badge, "Text", "Ad", 24, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold).rectTransform.Stretch();

            closeButton = UiKit.Button(media, "Close", "", UiKit.Chip, Color.white, 26, OnCloseClicked);
            ((RectTransform)closeButton.transform).Place(new Vector2(1, 1), new Vector2(-18, -18), new Vector2(300, 56));
            closeLabel = UiKit.Label(closeButton.transform, "Label", "", 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            closeLabel.rectTransform.Stretch(12, 2, 12, 2);

            if (isRewarded)
            {
                var track = UiKit.Panel(media, "Progress", new Color(0, 0, 0, 0.35f), false).rectTransform;
                track.anchorMin = new Vector2(0, 0);
                track.anchorMax = new Vector2(1, 0);
                track.pivot = new Vector2(0.5f, 0);
                track.sizeDelta = new Vector2(0, 10);
                track.anchoredPosition = Vector2.zero;
                progressFill = UiKit.Panel(track, "Fill", UiKit.Success, false);
                progressFill.rectTransform.anchorMin = Vector2.zero;
                progressFill.rectTransform.anchorMax = new Vector2(0, 1);
                progressFill.rectTransform.offsetMin = progressFill.rectTransform.offsetMax = Vector2.zero;

                rewardChip = UiKit.Panel(media, "RewardChip", new Color(0, 0, 0, 0.62f));
                rewardChip.rectTransform.Place(new Vector2(0, 0), new Vector2(18, 28), new Vector2(520, 60));
                rewardText = UiKit.Label(rewardChip.transform, "Text", "", 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
                rewardText.rectTransform.Stretch(16, 2, 16, 2);
            }

            UiKit.Label(card, "Sponsor", "Sponsored · " + data.Advertiser, 24, UiKit.Muted)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(24, -540), new Vector2(992, 36));
            UiKit.Label(card, "Title", data.Title, 46, UiKit.Ink, TextAnchor.MiddleLeft, FontStyle.Bold)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(24, -580), new Vector2(992, 64));
            UiKit.Label(card, "Body", data.Body, 30, UiKit.Muted, TextAnchor.UpperLeft)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(24, -656), new Vector2(640, 120));

            var cta = UiKit.Button(card, "Cta", data.Cta, UiKit.Accent, Color.white, 34, Click);
            ((RectTransform)cta.transform).Place(new Vector2(1, 0), new Vector2(-24, 24), new Vector2(320, 92));

            UpdateTimer();
            callbacks.Shown?.Invoke();
        }

        public void Tick(double now)
        {
            if (fullscreen == null) return;
            var elapsed = (float)(now - shownAt);
            if (!completed && elapsed >= duration)
            {
                completed = true;
                callbacks.Completed?.Invoke();
            }
            UpdateTimer();
        }

        private void UpdateTimer()
        {
            var remaining = Mathf.Max(0, Mathf.CeilToInt(duration - (float)(clock.Now - shownAt)));
            if (isRewarded)
            {
                progressFill.rectTransform.anchorMax = new Vector2(duration <= 0 ? 1 : Mathf.Clamp01((float)(clock.Now - shownAt) / duration), 1);
                closeButton.interactable = true;
                closeLabel.text = completed ? "Close  ×" : $"Skip · reward in {remaining}s";
                rewardText.text = completed ? $"Reward earned: {rewardLabel}" : $"Watch to earn: {rewardLabel}";
                rewardChip.color = completed ? UiKit.Success : new Color(0, 0, 0, 0.62f);
                // Fit the chip to its text so longer reward names are never cut off.
                var chip = rewardChip.rectTransform;
                var maxWidth = ((RectTransform)chip.parent).rect.width - 36;
                chip.sizeDelta = new Vector2(Mathf.Clamp(rewardText.preferredWidth + 36, 320, Mathf.Max(320, maxWidth)), chip.sizeDelta.y);
            }
            else
            {
                closeButton.interactable = completed;
                closeLabel.text = completed ? "Close  ×" : $"Close in {remaining}";
            }
        }

        private void OnCloseClicked()
        {
            // Interstitials can't be closed before the countdown; rewarded can be skipped (forfeiting the reward).
            if (!completed && !isRewarded) return;
            CloseFullscreen();
        }

        private void Click() => callbacks?.Clicked?.Invoke();

        private void CloseFullscreen()
        {
            if (fullscreen == null) return;
            var cb = callbacks;
            Object.Destroy(fullscreen);
            fullscreen = null;
            callbacks = null;
            cb.Closed?.Invoke();
        }

        // ---------------------------------------------------------------- banner

        public void ShowBanner(RectTransform slot, LoadedAd ad, PresenterCallbacks cb)
        {
            HideBanner();
            UiKit.EnsureEventSystem();
            var data = ad.Data;
            var h = slot.rect.height > 1 ? slot.rect.height : 120f;

            var bg = UiKit.Panel(slot, "GameSdkBanner", Color.white, true, Mathf.Clamp(h / 160f, 0.3f, 1f));
            bg.rectTransform.Stretch();
            banner = bg.gameObject;
            var button = banner.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => cb.Clicked?.Invoke());

            var pad = h * 0.12f;
            var iconSize = h - pad * 2;
            var icon = UiKit.Rect("Icon", bg.transform).Place(new Vector2(0, 0.5f), new Vector2(pad, 0), new Vector2(iconSize, iconSize));
            var raw = icon.gameObject.AddComponent<RawImage>();
            raw.texture = ad.Texture;
            raw.raycastTarget = false;

            var ctaWidth = h * 1.9f;
            var cta = UiKit.Button(bg.transform, "Cta", data.Cta, UiKit.Accent, Color.white, Mathf.RoundToInt(h * 0.2f),
                () => cb.Clicked?.Invoke(), Mathf.Clamp(h / 200f, 0.25f, 1f));
            ((RectTransform)cta.transform).Place(new Vector2(1, 0.5f), new Vector2(-pad, 0), new Vector2(ctaWidth, h * 0.52f));

            var textLeft = pad * 2 + iconSize;
            var textRight = pad * 2 + ctaWidth;
            var title = UiKit.Label(bg.transform, "Title", data.Title, Mathf.RoundToInt(h * 0.24f), UiKit.Ink, TextAnchor.LowerLeft, FontStyle.Bold);
            title.rectTransform.anchorMin = new Vector2(0, 0.5f);
            title.rectTransform.anchorMax = new Vector2(1, 1);
            title.rectTransform.offsetMin = new Vector2(textLeft, 0);
            title.rectTransform.offsetMax = new Vector2(-textRight, -pad * 0.6f);
            title.horizontalOverflow = HorizontalWrapMode.Overflow;

            var body = UiKit.Label(bg.transform, "Body", "Ad · " + data.Body, Mathf.RoundToInt(h * 0.17f), UiKit.Muted, TextAnchor.UpperLeft);
            body.rectTransform.anchorMin = new Vector2(0, 0);
            body.rectTransform.anchorMax = new Vector2(1, 0.5f);
            body.rectTransform.offsetMin = new Vector2(textLeft, pad * 0.4f);
            body.rectTransform.offsetMax = new Vector2(-textRight, -h * 0.04f);
        }

        public void HideBanner()
        {
            if (banner != null) Object.Destroy(banner);
            banner = null;
        }

        // ---------------------------------------------------------------- offer wall

        public void ShowOfferwall(OfferwallCallbacks cb)
        {
            if (offerwall != null) CloseOfferwall();
            EnsureCanvas();
            UiKit.EnsureEventSystem();
            offerwallCallbacks = cb;
            offerwall = new OfferwallView(canvas.transform, new OfferwallCallbacks
            {
                Start = id => offerwallCallbacks?.Start?.Invoke(id),
                Retry = () => offerwallCallbacks?.Retry?.Invoke(),
                Closed = CloseOfferwall,
            });
        }

        public void SetOfferwallLoading() => offerwall?.SetLoading();
        public void SetOfferwallError(string message) => offerwall?.SetError(message);
        public void SetOffers(OfferWallData wall) => offerwall?.SetOffers(wall);

        public void CloseOfferwall()
        {
            if (offerwall == null) return;
            var cb = offerwallCallbacks;
            offerwall.Destroy();
            offerwall = null;
            offerwallCallbacks = null;
            cb?.Closed?.Invoke();
        }

        // ---------------------------------------------------------------- canvas

        private void EnsureCanvas()
        {
            if (canvas != null) return;
            var go = new GameObject("GameSdkOverlay", typeof(RectTransform)) { layer = 5 };
            go.transform.SetParent(owner, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = Reference;
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
        }

        public void Dispose()
        {
            HideBanner();
            if (fullscreen != null) CloseFullscreen();
            CloseOfferwall();
            if (canvas != null) Object.Destroy(canvas.gameObject);
            canvas = null;
        }
    }
}
