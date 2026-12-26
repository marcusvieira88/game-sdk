using UnityEngine;

namespace Marcusvieira88.GameAds
{
    /// <summary>
    /// Project-wide defaults, stored at Assets/Resources/GameSdkSettings.asset so they load at runtime.
    /// Edit them in Tools > Game SDK > Settings.
    /// </summary>
    public sealed class GameSdkSettings : ScriptableObject
    {
        public const string ResourceName = "GameSdkSettings";
        public const string AssetPath = "Assets/Resources/" + ResourceName + ".asset";

        public SdkEnvironment Environment = SdkEnvironment.Development;
        public string DevelopmentAppKey = "";
        public string DevelopmentBaseUrl = GameSdkConfig.DefaultDevelopmentBaseUrl;
        public string ProductionAppKey = "";
        public string ProductionBaseUrl = "";
        public SdkLogLevel LogLevel = SdkLogLevel.Info;

        public static GameSdkSettings Load() => Resources.Load<GameSdkSettings>(ResourceName);

        public string AppKeyFor(SdkEnvironment env) =>
            env == SdkEnvironment.Development ? DevelopmentAppKey : ProductionAppKey;

        public string BaseUrlFor(SdkEnvironment env) =>
            env == SdkEnvironment.Development ? DevelopmentBaseUrl : ProductionBaseUrl;
    }
}
