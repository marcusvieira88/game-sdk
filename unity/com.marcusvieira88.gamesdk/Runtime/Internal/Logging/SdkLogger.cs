using System;
using UnityEngine;

namespace Marcusvieira88.GameAds.Internal
{
    internal sealed class SdkLogger
    {
        public const string Prefix = "[GameSdk] ";

        public SdkLogLevel Level = SdkLogLevel.Info;

        /// <summary>Mirror to the Unity console. Turned off in unit tests so expected warnings don't fail them.</summary>
        public bool WriteToConsole = true;

        public event Action<SdkLogLevel, string> Logged;

        public void Verbose(string message) => Write(SdkLogLevel.Verbose, message);
        public void Info(string message) => Write(SdkLogLevel.Info, message);
        public void Warn(string message) => Write(SdkLogLevel.Warning, message);
        public void Error(string message) => Write(SdkLogLevel.Error, message);

        private void Write(SdkLogLevel level, string message)
        {
            if (level < Level || Level == SdkLogLevel.None) return;
            if (WriteToConsole)
            {
                switch (level)
                {
                    case SdkLogLevel.Error: Debug.LogError(Prefix + message); break;
                    case SdkLogLevel.Warning: Debug.LogWarning(Prefix + message); break;
                    default: Debug.Log(Prefix + message); break;
                }
            }
            try
            {
                Logged?.Invoke(level, message);
            }
            catch
            {
                // A faulty host log handler must never break the SDK.
            }
        }
    }
}
