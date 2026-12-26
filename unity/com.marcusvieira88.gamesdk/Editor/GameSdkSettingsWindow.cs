using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace Marcusvieira88.GameAds.Editor
{
    /// <summary>Tools > Game SDK > Settings: edit the settings asset and check the API is reachable.</summary>
    public sealed class GameSdkSettingsWindow : EditorWindow
    {
        private GameSdkSettings settings;
        private SerializedObject serialized;
        private UnityWebRequest probe;
        private string probeResult;

        [MenuItem("Tools/Game SDK/Settings", priority = 0)]
        public static void Open()
        {
            var window = GetWindow<GameSdkSettingsWindow>("Game SDK");
            window.minSize = new Vector2(420, 330);
        }

        [MenuItem("Tools/Game SDK/Open API Dashboard", priority = 20)]
        public static void OpenDashboard()
        {
            var s = GameSdkSettings.Load();
            var url = s != null ? s.BaseUrlFor(s.Environment) : GameSdkConfig.DefaultDevelopmentBaseUrl;
            Application.OpenURL((string.IsNullOrEmpty(url) ? GameSdkConfig.DefaultDevelopmentBaseUrl : url).TrimEnd('/') + "/admin");
        }

        public static GameSdkSettings GetOrCreateSettings()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameSdkSettings>(GameSdkSettings.AssetPath);
            if (existing != null) return existing;
            Directory.CreateDirectory(Path.GetDirectoryName(GameSdkSettings.AssetPath) ?? "Assets/Resources");
            var created = CreateInstance<GameSdkSettings>();
            AssetDatabase.CreateAsset(created, GameSdkSettings.AssetPath);
            AssetDatabase.SaveAssets();
            return created;
        }

        private void OnEnable()
        {
            settings = AssetDatabase.LoadAssetAtPath<GameSdkSettings>(GameSdkSettings.AssetPath);
            serialized = settings != null ? new SerializedObject(settings) : null;
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField($"Game SDK v{GameSdk.Version}", EditorStyles.boldLabel);
            EditorGUILayout.Space();

            if (settings == null)
            {
                EditorGUILayout.HelpBox("No settings asset yet. It lives in Assets/Resources so the SDK can load it at runtime.", MessageType.Info);
                if (GUILayout.Button("Create settings asset"))
                {
                    settings = GetOrCreateSettings();
                    serialized = new SerializedObject(settings);
                }
                return;
            }

            serialized.Update();
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(GameSdkSettings.Environment)));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Development", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(GameSdkSettings.DevelopmentAppKey)), new GUIContent("App key"));
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(GameSdkSettings.DevelopmentBaseUrl)), new GUIContent("API URL"));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Production", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(GameSdkSettings.ProductionAppKey)), new GUIContent("App key"));
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(GameSdkSettings.ProductionBaseUrl)), new GUIContent("API URL"));
            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(serialized.FindProperty(nameof(GameSdkSettings.LogLevel)));
            serialized.ApplyModifiedProperties();

            EditorGUILayout.Space();
            var url = settings.BaseUrlFor(settings.Environment);
            if (!string.IsNullOrEmpty(url) && url.StartsWith("http://") && PlayerSettings.insecureHttpOption == InsecureHttpOption.NotAllowed)
            {
                EditorGUILayout.HelpBox("The API URL uses plain HTTP, which Unity blocks by default.", MessageType.Warning);
                if (GUILayout.Button("Allow HTTP in development builds"))
                    PlayerSettings.insecureHttpOption = InsecureHttpOption.DevelopmentOnly;
            }

            using (new EditorGUI.DisabledScope(probe != null || string.IsNullOrEmpty(url)))
            {
                if (GUILayout.Button(probe != null ? "Testing…" : "Test connection")) StartProbe(url);
            }
            if (!string.IsNullOrEmpty(probeResult)) EditorGUILayout.HelpBox(probeResult, probeResult.StartsWith("OK") ? MessageType.Info : MessageType.Error);
        }

        private void StartProbe(string url)
        {
            probeResult = null;
            probe = UnityWebRequest.Get(url.TrimEnd('/') + "/health");
            probe.timeout = 5;
            probe.SendWebRequest();
            EditorApplication.update += PollProbe;
        }

        private void PollProbe()
        {
            if (probe == null || !probe.isDone) return;
            EditorApplication.update -= PollProbe;
            probeResult = probe.result == UnityWebRequest.Result.Success
                ? $"OK: {probe.downloadHandler.text}"
                : $"Could not reach {probe.url}: {probe.error}. Is the API running (npm run start:dev)?";
            probe.Dispose();
            probe = null;
            Repaint();
        }
    }
}
