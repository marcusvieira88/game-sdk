using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if GAMEADS_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>Builds uGUI from code: no prefabs, fonts or sprites to import, so the package stays self-contained.</summary>
    internal static class UiKit
    {
        public static readonly Color Ink = new Color(0.11f, 0.12f, 0.16f);
        public static readonly Color Muted = new Color(0.40f, 0.42f, 0.48f);
        public static readonly Color Accent = new Color(0.20f, 0.47f, 0.98f);
        public static readonly Color Success = new Color(0.12f, 0.62f, 0.36f);
        public static readonly Color Scrim = new Color(0.03f, 0.04f, 0.07f, 0.84f);
        public static readonly Color Chip = new Color(0f, 0f, 0f, 0.62f);

        private const int SpriteSize = 64;
        private const int CornerRadius = 28;
        private static Font font;
        private static Sprite rounded;

        public static Font Font => font != null ? font : (font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

        /// <summary>A white rounded rectangle, 9-sliced so it stretches to any size and keeps its corners.</summary>
        public static Sprite Rounded
        {
            get
            {
                if (rounded != null) return rounded;
                var texture = new Texture2D(SpriteSize, SpriteSize, TextureFormat.RGBA32, false)
                {
                    name = "GameSdkRounded",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                var pixels = new Color32[SpriteSize * SpriteSize];
                for (var y = 0; y < SpriteSize; y++)
                for (var x = 0; x < SpriteSize; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var dx = Mathf.Max(0, Mathf.Max(CornerRadius - px, px - (SpriteSize - CornerRadius)));
                    var dy = Mathf.Max(0, Mathf.Max(CornerRadius - py, py - (SpriteSize - CornerRadius)));
                    var alpha = Mathf.Clamp01(CornerRadius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * SpriteSize + x] = new Color32(255, 255, 255, (byte)(alpha * 255));
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                rounded = Sprite.Create(texture, new Rect(0, 0, SpriteSize, SpriteSize), new Vector2(0.5f, 0.5f), 100, 0,
                    SpriteMeshType.FullRect, new Vector4(CornerRadius, CornerRadius, CornerRadius, CornerRadius));
                rounded.name = "GameSdkRounded";
                rounded.hideFlags = HideFlags.HideAndDontSave;
                return rounded;
            }
        }

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static RectTransform Stretch(this RectTransform rt, float left = 0, float bottom = 0, float right = 0, float top = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        /// <summary>Anchor and pivot at the same normalized point, then offset and size.</summary>
        public static RectTransform Place(this RectTransform rt, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            return rt;
        }

        public static Image Panel(Transform parent, string name, Color color, bool rounded = true, float cornerScale = 1f)
        {
            var image = Rect(name, parent).gameObject.AddComponent<Image>();
            image.color = color;
            if (rounded)
            {
                image.sprite = Rounded;
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 1f / Mathf.Max(0.05f, cornerScale);
            }
            return image;
        }

        public static Text Label(Transform parent, string name, string text, int size, Color color,
            TextAnchor alignment = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Normal)
        {
            var label = Rect(name, parent).gameObject.AddComponent<Text>();
            label.font = Font;
            label.text = text;
            label.fontSize = size;
            label.fontStyle = style;
            label.color = color;
            label.alignment = alignment;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.raycastTarget = false;
            return label;
        }

        public static Button Button(Transform parent, string name, string text, Color background, Color foreground,
            int fontSize, Action onClick, float cornerScale = 1f)
        {
            var image = Panel(parent, name, background, true, cornerScale);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.92f, 0.92f, 0.92f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            colors.disabledColor = new Color(1f, 1f, 1f, 0.75f);
            button.colors = colors;
            if (onClick != null) button.onClick.AddListener(() => onClick());
            if (!string.IsNullOrEmpty(text))
            {
                var label = Label(image.transform, "Label", text, fontSize, foreground, TextAnchor.MiddleCenter, FontStyle.Bold);
                label.rectTransform.Stretch(12, 4, 12, 4);
            }
            return button;
        }

        /// <summary>Buttons need an EventSystem. Reuse the game's; create one only if the scene has none.</summary>
        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null || UnityEngine.Object.FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem (GameSdk)");
            go.AddComponent<EventSystem>();
#if GAMEADS_INPUT_SYSTEM
            go.AddComponent<InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
            UnityEngine.Object.DontDestroyOnLoad(go);
        }
    }
}
