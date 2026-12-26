using System;
using System.Collections.Generic;
using System.IO;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>Tiny key/value persistence for SDK state (install id, queued events, reward bookkeeping).</summary>
    internal interface IStorage
    {
        string Read(string key);
        void Write(string key, string value);
        void Delete(string key);
    }

    /// <summary>One JSON file per key in its own folder, so it never collides with the game's PlayerPrefs or saves.</summary>
    internal sealed class FileStorage : IStorage
    {
        private readonly string directory;
        private readonly SdkLogger log;

        public FileStorage(string directory, SdkLogger log)
        {
            this.directory = directory;
            this.log = log;
            Directory.CreateDirectory(directory);
        }

        private string PathFor(string key) => Path.Combine(directory, key + ".json");

        public string Read(string key)
        {
            try
            {
                var path = PathFor(key);
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception e)
            {
                log.Warn($"Could not read '{key}': {e.Message}");
                return null;
            }
        }

        public void Write(string key, string value)
        {
            var path = PathFor(key);
            var tmp = path + ".tmp";
            try
            {
                // Write-then-rename so a crash mid-write never leaves a truncated file behind.
                File.WriteAllText(tmp, value);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception e)
            {
                log.Warn($"Could not write '{key}': {e.Message}");
            }
        }

        public void Delete(string key)
        {
            try
            {
                File.Delete(PathFor(key));
            }
            catch (Exception e)
            {
                log.Warn($"Could not delete '{key}': {e.Message}");
            }
        }
    }

    internal sealed class MemoryStorage : IStorage
    {
        public readonly Dictionary<string, string> Data = new Dictionary<string, string>();

        public string Read(string key) => Data.TryGetValue(key, out var v) ? v : null;
        public void Write(string key, string value) => Data[key] = value;
        public void Delete(string key) => Data.Remove(key);
    }

    internal static class IdentityStore
    {
        private const string Key = "install";

        /// <summary>A random id created on first launch. Not derived from the device, so it carries no PII.</summary>
        public static string GetOrCreateInstallId(IStorage storage)
        {
            if (Json.TryParseObject(storage.Read(Key), out var obj))
            {
                var existing = obj.Str("installId");
                if (!string.IsNullOrEmpty(existing)) return existing;
            }
            var id = Guid.NewGuid().ToString("N");
            storage.Write(Key, Json.Serialize(new Dictionary<string, object>
            {
                ["installId"] = id,
                ["createdAt"] = DateTime.UtcNow,
            }));
            return id;
        }
    }
}
