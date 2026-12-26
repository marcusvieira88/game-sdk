using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Marcusvieira88.GameAds.Editor
{
    /// <summary>Warns, without failing the build, about SDK settings that would break ads in the player.</summary>
    internal sealed class BuildValidator : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            const string prefix = "[GameSdk] ";
            var settings = GameSdkSettings.Load();
            if (settings == null)
            {
                Debug.Log(prefix + "No GameSdkSettings asset; the game must pass a GameSdkConfig to Initialize.");
                return;
            }
            var env = settings.Environment;
            var url = settings.BaseUrlFor(env) ?? "";
            if (string.IsNullOrWhiteSpace(settings.AppKeyFor(env)))
                Debug.LogWarning(prefix + $"No {env} app key set: ads will not load in this build.");
            var development = (report.summary.options & BuildOptions.Development) != 0;
            if (env == SdkEnvironment.Development && !development)
                Debug.LogWarning(prefix + "Release build is using the Development environment (local API).");
            if (url.StartsWith("http://"))
            {
                var http = PlayerSettings.insecureHttpOption;
                if (http == InsecureHttpOption.NotAllowed || (http == InsecureHttpOption.DevelopmentOnly && !development))
                    Debug.LogWarning(prefix + $"API URL {url} is plain HTTP but this build blocks HTTP (Player Settings > Allow downloads over HTTP).");
            }
        }
    }
}
