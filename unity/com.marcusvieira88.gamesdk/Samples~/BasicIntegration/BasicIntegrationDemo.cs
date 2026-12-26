using System.Collections.Generic;
using Marcusvieira88.GameAds;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

/// <summary>
/// Minimal integration of the Game SDK: initialize, show each ad format, and credit rewards safely.
/// Drop it on an empty GameObject in an empty scene and press Play (with the API running locally).
/// </summary>
public sealed class BasicIntegrationDemo : MonoBehaviour
{
    [Tooltip("Used when there is no GameSdkSettings asset (Tools > Game SDK > Settings).")]
    public string fallbackAppKey = "app_dogpark_dev";

    private const string PointsKey = "demo.points";
    private const string CreditedKey = "demo.credited";

    private Text statusText, pointsText, logText;
    private RectTransform bannerSlot;
    private bool bannerVisible;
    private readonly Queue<string> log = new Queue<string>();
    private readonly HashSet<string> credited = new HashSet<string>();

    private void Start()
    {
        BuildUi();
        foreach (var id in PlayerPrefs.GetString(CreditedKey, "").Split(','))
            if (id.Length > 0) credited.Add(id);

        // 1. Subscribe before initializing so no event is missed.
        GameSdk.OnStatusChanged += status => Log($"Status: {status}");
        GameSdk.OnAdShown += ad => Log($"Shown: {ad}");
        GameSdk.OnAdClosed += ad => Log($"Closed: {ad.Placement}");
        GameSdk.OnAdClicked += ad => Log($"Clicked: {ad.Title}");
        GameSdk.OnAdFailed += (placement, error) => { if (error.Code != SdkErrorCode.NoFill) Log($"{placement} failed: {error.Message}"); };
        GameSdk.OnError += error => Log($"Error: {error}");
        GameSdk.OnRewardGrantRequested += OnReward;

        // 2. Initialize: settings asset if present, else the fallback key against the local API.
        var config = GameSdkConfig.FromSettings();
        if (string.IsNullOrEmpty(config.AppKey)) config.AppKey = fallbackAppKey;
        config.UserId = "demo-player";
        config.ConsentGiven = true;
        GameSdk.Initialize(config);
    }

    // 3. Rewards arrive at least once: de-duplicate by grant id, credit, persist, then acknowledge.
    private void OnReward(RewardGrant grant)
    {
        if (credited.Add(grant.Id))
        {
            PlayerPrefs.SetInt(PointsKey, PlayerPrefs.GetInt(PointsKey) + grant.Amount);
            PlayerPrefs.SetString(CreditedKey, string.Join(",", credited));
            PlayerPrefs.Save();
            Log($"Reward credited: {grant.Label}");
        }
        GameSdk.AcknowledgeGrant(grant.Id);
    }

    private void Update()
    {
        var s = GameSdk.Status;
        statusText.text = $"SDK {GameSdk.Version} · {s}   |   interstitial {(GameSdk.IsAdReady(AdPlacement.Interstitial) ? "ready" : "…")}" +
                          $"   rewarded {(GameSdk.IsAdReady(AdPlacement.Rewarded) ? "ready" : "…")}";
        pointsText.text = $"{PlayerPrefs.GetInt(PointsKey)} points";
    }

    private void ToggleBanner()
    {
        bannerVisible = !bannerVisible;
        if (bannerVisible) GameSdk.ShowBanner(bannerSlot);
        else GameSdk.HideBanner();
        Log(bannerVisible ? "Banner requested" : "Banner hidden");
    }

    private void Log(string line)
    {
        log.Enqueue(line);
        while (log.Count > 9) log.Dequeue();
        if (logText != null) logText.text = string.Join("\n", log);
    }

    // ------------------------------------------------------------------ plain uGUI built in code

    private void BuildUi()
    {
        if (FindAnyObjectByType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            es.AddComponent<InputSystemUIInputModule>();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
        }
        var canvasGo = new GameObject("DemoCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        var root = canvasGo.transform;

        var bg = NewRect("Background", root);
        Stretch(bg);
        bg.gameObject.AddComponent<Image>().color = new Color(0.93f, 0.95f, 0.98f);

        Text(root, "Game SDK · Basic Integration", 56, FontStyle.Bold, new Vector2(0, -70), new Vector2(1600, 80));
        statusText = Text(root, "", 28, FontStyle.Normal, new Vector2(0, -140), new Vector2(1800, 44));
        pointsText = Text(root, "", 72, FontStyle.Bold, new Vector2(0, -240), new Vector2(1000, 100));

        Button(root, "Show Interstitial", new Vector2(-420, -400), GameSdk.ShowInterstitial);
        Button(root, "Watch Ad for Points", new Vector2(0, -400), () => GameSdk.ShowRewarded("demo_points"));
        Button(root, "Toggle Banner", new Vector2(420, -400), ToggleBanner);
        Button(root, "Track Custom Event", new Vector2(0, -520),
            () => { GameSdk.TrackEvent("demo_button", new Dictionary<string, object> { ["time"] = Time.time }); Log("Custom event queued"); });

        logText = Text(root, "", 26, FontStyle.Normal, new Vector2(0, -630), new Vector2(1400, 300));
        logText.alignment = TextAnchor.UpperLeft;
        logText.color = new Color(0.3f, 0.32f, 0.38f);

        bannerSlot = NewRect("BannerSlot", root);
        bannerSlot.anchorMin = bannerSlot.anchorMax = bannerSlot.pivot = new Vector2(0.5f, 0);
        bannerSlot.anchoredPosition = new Vector2(0, 30);
        bannerSlot.sizeDelta = new Vector2(960, 130);
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    private static Text Text(Transform parent, string content, int size, FontStyle style, Vector2 pos, Vector2 box)
    {
        var rt = NewRect("Text", parent);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1);
        rt.anchoredPosition = pos;
        rt.sizeDelta = box;
        var t = rt.gameObject.AddComponent<Text>();
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.text = content;
        t.fontSize = size;
        t.fontStyle = style;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = new Color(0.12f, 0.13f, 0.18f);
        return t;
    }

    private static void Button(Transform parent, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick)
    {
        var rt = NewRect(label, parent);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(380, 96);
        var img = rt.gameObject.AddComponent<Image>();
        img.color = new Color(0.2f, 0.47f, 0.98f);
        var button = rt.gameObject.AddComponent<UnityEngine.UI.Button>();
        button.targetGraphic = img;
        button.onClick.AddListener(onClick);
        var text = Text(rt, label, 30, FontStyle.Bold, Vector2.zero, Vector2.zero);
        Stretch(text.rectTransform);
        text.color = Color.white;
    }
}
