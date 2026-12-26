using System;

namespace Marcusvieira88.GameAds
{
    /// <summary>Options for <see cref="GameSdk.Initialize"/>. Use <see cref="FromSettings"/> to read the project settings asset.</summary>
    [Serializable]
    public sealed class GameSdkConfig
    {
        public const string DefaultDevelopmentBaseUrl = "http://localhost:3000";

        /// <summary>Identifies the game on the ad server, for example "app_dogpark_dev". Required.</summary>
        public string AppKey;

        /// <summary>Optional id of the player in the game's own systems; forwarded in reward postbacks. Never use an email or other PII.</summary>
        public string UserId;

        public SdkEnvironment Environment = SdkEnvironment.Development;

        /// <summary>API root. Optional in Development (defaults to localhost:3000), required in Production.</summary>
        public string BaseUrl;

        public SdkLogLevel LogLevel = SdkLogLevel.Info;

        /// <summary>The game owns consent. Pass the player's choice; it is stored with the install so the server can restrict targeting.</summary>
        public bool ConsentGiven;

        /// <summary>Keep an interstitial and a rewarded ad loaded in the background so they show instantly.</summary>
        public bool AutoPreload = true;

        /// <summary>Pause AudioListener while a full-screen ad is visible.</summary>
        public bool PauseAudioDuringAds;

        /// <summary>Builds a config from Resources/GameSdkSettings (created with Tools > Game SDK > Settings).</summary>
        public static GameSdkConfig FromSettings()
        {
            var settings = GameSdkSettings.Load();
            if (settings == null) return new GameSdkConfig();
            return new GameSdkConfig
            {
                AppKey = settings.AppKeyFor(settings.Environment),
                Environment = settings.Environment,
                BaseUrl = settings.BaseUrlFor(settings.Environment),
                LogLevel = settings.LogLevel,
            };
        }

        internal string ResolveBaseUrl()
        {
            if (!string.IsNullOrWhiteSpace(BaseUrl)) return BaseUrl.Trim().TrimEnd('/');
            return Environment == SdkEnvironment.Development ? DefaultDevelopmentBaseUrl : null;
        }

        internal GameSdkConfig Clone() => (GameSdkConfig)MemberwiseClone();
    }
}
