using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// The full-page offer wall, built in uGUI from code on the SDK's overlay canvas (reference 1920×1080):
    /// a header, then one card per offer (artwork, game, goals with their rewards, progress and a Play button).
    /// </summary>
    internal sealed class OfferwallView
    {
        private static readonly Color Page = new Color(0.955f, 0.96f, 0.975f);
        private static readonly Color Line = new Color(0.89f, 0.90f, 0.93f);
        private static readonly Vector2 CardSize = new Vector2(540, 790);
        private const float CardGap = 40;

        private readonly OfferwallCallbacks callbacks;
        private readonly GameObject root;
        private readonly RectTransform content;
        private readonly Text title, subtitle;

        public OfferwallView(Transform canvas, OfferwallCallbacks callbacks)
        {
            this.callbacks = callbacks;
            var rt = UiKit.Rect("Offerwall", canvas).Stretch();
            root = rt.gameObject;
            UiKit.Panel(rt, "Page", Page, false).rectTransform.Stretch(); // also blocks clicks to the game

            title = UiKit.Label(rt, "Title", "Play games, earn rewards", 54, UiKit.Ink, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.rectTransform.Place(new Vector2(0, 1), new Vector2(110, -40), new Vector2(1400, 70));
            subtitle = UiKit.Label(rt, "Subtitle", "", 28, UiKit.Muted);
            subtitle.rectTransform.Place(new Vector2(0, 1), new Vector2(110, -112), new Vector2(1400, 44));

            var close = UiKit.Button(rt, "Close", "×", Color.white, UiKit.Ink, 56, () => callbacks.Closed?.Invoke(), 2f);
            ((RectTransform)close.transform).Place(new Vector2(1, 1), new Vector2(-60, -44), new Vector2(92, 92));

            var footer = UiKit.Label(rt, "Footer",
                "Sponsored offers from other game studios. Rewards arrive a few moments after you reach each goal.",
                24, UiKit.Muted, TextAnchor.MiddleCenter);
            footer.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0, 26), new Vector2(1700, 40));

            content = UiKit.Rect("Content", rt);
            content.anchorMin = Vector2.zero;
            content.anchorMax = Vector2.one;
            content.offsetMin = new Vector2(0, 76);
            content.offsetMax = new Vector2(0, -180);
        }

        public void SetLoading() => Message("Loading offers…", false);

        public void SetError(string message) => Message(message, true);

        public void SetOffers(OfferWallData wall)
        {
            Clear();
            title.text = wall.Title;
            subtitle.text = wall.Subtitle;
            var n = wall.Offers.Count;
            var total = n * CardSize.x + (n - 1) * CardGap;
            for (var i = 0; i < n; i++)
            {
                var x = -total / 2 + CardSize.x / 2 + i * (CardSize.x + CardGap);
                BuildCard(wall.Offers[i], new Vector2(x, 0));
            }
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
        }

        // ---------------------------------------------------------------- pieces

        private void Clear()
        {
            for (var i = content.childCount - 1; i >= 0; i--) Object.Destroy(content.GetChild(i).gameObject);
        }

        private void Message(string text, bool retry)
        {
            Clear();
            UiKit.Label(content, "Message", text, 34, UiKit.Muted, TextAnchor.MiddleCenter)
                .rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0, 40), new Vector2(1200, 80));
            if (!retry) return;
            var button = UiKit.Button(content, "Retry", "Try again", UiKit.Accent, Color.white, 32, () => callbacks.Retry?.Invoke());
            ((RectTransform)button.transform).Place(new Vector2(0.5f, 0.5f), new Vector2(0, -60), new Vector2(300, 84));
        }

        private void BuildCard(OfferData offer, Vector2 position)
        {
            var card = UiKit.Panel(content, "Offer_" + offer.Id, Color.white).rectTransform
                .Place(new Vector2(0.5f, 0.5f), position, CardSize);
            var inner = CardSize.x - 56;

            // Artwork with rounded top corners (the mask is a rounded panel; its lower corners are hidden by the card).
            var heroMask = UiKit.Panel(card, "HeroMask", Color.white).rectTransform.Place(new Vector2(0.5f, 1), Vector2.zero, new Vector2(CardSize.x, 250));
            heroMask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            var hero = UiKit.Rect("Hero", heroMask).Stretch(0, -40, 0, 0).gameObject.AddComponent<RawImage>();
            hero.raycastTarget = false;
            if (offer.Hero != null) hero.texture = offer.Hero;
            else hero.color = offer.Accent;

            // Icon overlapping the artwork
            var iconFrame = UiKit.Panel(card, "IconFrame", Color.white, true, 0.9f).rectTransform.Place(new Vector2(0, 1), new Vector2(24, -178), new Vector2(140, 140));
            var iconMask = UiKit.Panel(iconFrame, "IconMask", Color.white, true, 0.8f).rectTransform.Stretch(6, 6, 6, 6);
            iconMask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            var icon = UiKit.Rect("Icon", iconMask).Stretch().gameObject.AddComponent<RawImage>();
            icon.raycastTarget = false;
            if (offer.Icon != null) icon.texture = offer.Icon;
            else icon.color = offer.Accent;

            UiKit.Label(card, "Game", offer.Game, 36, UiKit.Ink, TextAnchor.MiddleLeft, FontStyle.Bold)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(180, -258), new Vector2(CardSize.x - 200, 48));
            UiKit.Label(card, "Advertiser", offer.Advertiser, 24, UiKit.Muted)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(180, -304), new Vector2(CardSize.x - 200, 34));
            UiKit.Label(card, "Tagline", offer.Tagline, 25, UiKit.Muted, TextAnchor.UpperLeft)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(28, -340), new Vector2(inner, 70));

            // Total reward, or progress once the player has started (same slot, so the goal rows never move)
            if (offer.InProgress || offer.EarnedAmount > 0)
            {
                var progressText = offer.IsComplete
                    ? $"All goals reached! {Amount(offer.EarnedAmount)} {offer.RewardUnit} earned"
                    : $"Earned {Amount(offer.EarnedAmount)} of {Amount(offer.TotalAmount)} {offer.RewardUnit}";
                UiKit.Label(card, "Earned", progressText, 26, UiKit.Ink, TextAnchor.MiddleLeft, FontStyle.Bold)
                    .rectTransform.Place(new Vector2(0, 1), new Vector2(28, -418), new Vector2(inner, 34));
                var track = UiKit.Panel(card, "Track", Line, true, 3f).rectTransform.Place(new Vector2(0, 1), new Vector2(28, -460), new Vector2(inner, 18));
                var fill = UiKit.Panel(track, "Fill", offer.Accent, true, 3f).rectTransform;
                var k = offer.TotalAmount > 0 ? Mathf.Clamp01(offer.EarnedAmount / (float)offer.TotalAmount) : 0;
                fill.anchorMin = Vector2.zero;
                fill.anchorMax = new Vector2(Mathf.Max(0.04f, k), 1);
                fill.offsetMin = fill.offsetMax = Vector2.zero;
            }
            else
            {
                var pill = UiKit.Panel(card, "Reward", offer.Accent).rectTransform.Place(new Vector2(0, 1), new Vector2(28, -418), new Vector2(inner, 62));
                UiKit.Label(pill, "Text", $"Earn up to {Amount(offer.TotalAmount)} {offer.RewardUnit}", 28, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold)
                    .rectTransform.Stretch(12, 0, 12, 0);
            }

            // Goals
            var y = -500f;
            for (var i = 0; i < offer.Steps.Count; i++)
            {
                var step = offer.Steps[i];
                var dot = UiKit.Panel(card, "Dot" + i, step.Done ? UiKit.Success : Line, true, 2f).rectTransform
                    .Place(new Vector2(0, 1), new Vector2(28, y), new Vector2(42, 42));
                UiKit.Label(dot, "N", step.Done ? "✓" : (i + 1).ToString(), 24, step.Done ? Color.white : UiKit.Muted,
                    TextAnchor.MiddleCenter, FontStyle.Bold).rectTransform.Stretch();
                UiKit.Label(card, "Step" + i, step.Title, 25, step.Done ? UiKit.Muted : UiKit.Ink)
                    .rectTransform.Place(new Vector2(0, 1), new Vector2(84, y + 4), new Vector2(inner - 190, 50));
                UiKit.Label(card, "Amount" + i, "+" + Amount(step.Amount), 26, UiKit.Success, TextAnchor.MiddleRight, FontStyle.Bold)
                    .rectTransform.Place(new Vector2(0, 1), new Vector2(CardSize.x - 28 - 140, y + 4), new Vector2(140, 50));
                y -= 60;
            }

            var label = offer.IsComplete ? "Completed" : offer.InProgress ? "Continue playing" : "Play & earn";
            var cta = UiKit.Button(card, "Play", label, offer.IsComplete ? Line : offer.Accent,
                offer.IsComplete ? UiKit.Muted : Color.white, 32, () => callbacks.Start?.Invoke(offer.Id));
            cta.interactable = !offer.IsComplete;
            ((RectTransform)cta.transform).Place(new Vector2(0.5f, 0), new Vector2(0, 28), new Vector2(inner, 88));
        }

        private static string Amount(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }
}
