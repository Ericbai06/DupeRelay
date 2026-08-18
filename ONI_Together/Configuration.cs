using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PeterHan.PLib.Options;
using UnityEngine;

namespace ONI_Together
{
    [Serializable]
    [ConfigFile(SharedConfigLocation: true)]
    public class Configuration : SingletonOptions<Configuration>, IOptions
    {
 
        [JsonProperty]
        public HostSettings Host { get; set; } = new HostSettings();

        [JsonProperty]
        public ClientSettings Client { get; set; } = new ClientSettings();

        [Option("STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.MAX_MESSAGES_PER_POLL", "STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.MAX_MESSAGES_PER_POLL", "STRINGS.UI.CONFIGURATION.HEADERS.A_HOST_SETTINGS")]
        [JsonIgnore]
        public int HostMaxMessagesPerPoll
        {
            get => Host.MaxMessagesPerPoll;
            set => Host.MaxMessagesPerPoll = Mathf.Clamp(value, 1, 1024);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.HOST_SETTINGS.SERVER_SETTINGS.TIMEOUT_SECONDS", "STRINGS.UI.CONFIGURATION.TOOLTIPS.HOST_SETTINGS.SERVER_SETTINGS.TIMEOUT_SECONDS", "STRINGS.UI.CONFIGURATION.HEADERS.A_HOST_SETTINGS")]
        [JsonIgnore]
        public int HostTimeoutSeconds
        {
            get => Host.TimeoutSeconds;
            set => Host.TimeoutSeconds = Mathf.Max(value, 30);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.CLIENT_SETTINGS.MAX_MESSAGES_PER_POLL", "STRINGS.UI.CONFIGURATION.TOOLTIPS.CLIENT_SETTINGS.MAX_MESSAGES_PER_POLL", "STRINGS.UI.CONFIGURATION.HEADERS.B_CLIENT_SETTINGS")]
        [JsonIgnore]
        public int ClientMaxMessagesPerPoll
        {
            get => Client.MaxMessagesPerPoll;
            set => Client.MaxMessagesPerPoll = Mathf.Clamp(value, 1, 1024);
        }

        [Option("STRINGS.UI.CONFIGURATION.TITLES.CLIENT_SETTINGS.TIMEOUT_SECONDS", "STRINGS.UI.CONFIGURATION.TOOLTIPS.CLIENT_SETTINGS.TIMEOUT_SECONDS", "STRINGS.UI.CONFIGURATION.HEADERS.B_CLIENT_SETTINGS")]
        [JsonIgnore]
        public int ClientTimeoutSeconds
        {
            get => Client.TimeoutSeconds;
            set => Client.TimeoutSeconds = Mathf.Max(value, 30);
        }

        public static T GetHostProperty<T>(string propertyName)
        {
            return Instance.GetProperty<T>(Instance.Host, propertyName);
        }

        public static T GetClientProperty<T>(string propertyName)
        {
            return Instance.GetProperty<T>(Instance.Client, propertyName);
        }

        private T GetProperty<T>(object obj, string propertyName)
        {
            var prop = obj.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);

            if (prop == null)
                throw new ArgumentException($"Property '{propertyName}' not found on {obj.GetType().Name}");

            if (!typeof(T).IsAssignableFrom(prop.PropertyType))
                throw new InvalidCastException($"Property '{propertyName}' is of type {prop.PropertyType}, not {typeof(T)}");

            return (T)prop.GetValue(obj);
        }

        public void Save()
        {
            POptions.WriteSettings(this);
        }

        /// <summary>
        /// Keys that a retired setting left behind in an existing
        /// <c>config.json</c>, as section then key.
        /// </summary>
        /// <remarks>
        /// Six PLib <c>[Option]</c> knobs were shown on the mod settings screen
        /// with no reader anywhere in the mod, so moving them changed nothing:
        /// the host save-transfer chunk size, pause-on-disconnect, the two
        /// cursor colour knobs, and the two loading-screen knobs. Retiring the
        /// knob is only half the job -- a player who ever opened that screen has
        /// the values on disk, and Newtonsoft would go on quietly skipping them
        /// forever. They are removed from the file instead, so the persisted
        /// shape matches the shape this build actually has.
        ///
        /// <c>Host.Server</c> is the whole <c>ServerSettings</c> object: its one
        /// member was <c>PauseSimOnPlayerDisconnect</c>, so the retired knob
        /// takes its container with it rather than leaving <c>"Server":{}</c>.
        /// </remarks>
        private static readonly string[][] RetiredSettingKeys =
        {
            new[] { "Host", "SaveFileTransferChunkKB" },
            new[] { "Host", "Server" },
            new[] { "Client", "UseRandomPlayerColor" },
            new[] { "Client", "PlayerColor" },
            new[] { "Client", "PuftAsLoadingIcon" },
            new[] { "Client", "UseCustomLoadingScreenColor" },
        };

        /// <summary>
        /// Removes every retired setting from the persisted configuration file.
        /// </summary>
        /// <remarks>
        /// This runs against the same file <see cref="POptions"/> reads and
        /// writes -- <see cref="POptions.GetConfigFilePath"/> resolves the very
        /// path <c>ReadSettings</c> would open -- and it runs before anything
        /// materialises <see cref="SingletonOptions{T}.Instance"/>, so a load
        /// that follows sees a file with only live keys in it.
        ///
        /// Every failure is a no-op on purpose. A player whose config cannot be
        /// parsed, read or written must still get a mod that loads: the live
        /// settings are read by <c>POptions.ReadSettings</c> on their own path,
        /// which falls back to defaults, and losing the prune costs nothing but
        /// six dead keys.
        /// </remarks>
        public static void PruneRetiredSettings()
            => PruneRetiredSettings(
                POptions.GetConfigFilePath(typeof(Configuration)));

        /// <summary>
        /// Removes every retired setting from one configuration file.
        /// </summary>
        /// <param name="configFilePath">The file to rewrite.</param>
        /// <returns>
        /// True when the file contained a retired key and was rewritten
        /// without it; false when there was nothing to remove, or when the
        /// file could not be read or written.
        /// </returns>
        public static bool PruneRetiredSettings(string configFilePath)
        {
            if (string.IsNullOrEmpty(configFilePath)) return false;

            JObject root;
            try
            {
                if (!File.Exists(configFilePath)) return false;
                using (var reader = new JsonTextReader(
                    File.OpenText(configFilePath)))
                {
                    reader.MaxDepth = POptions.MAX_SERIALIZATION_DEPTH;
                    root = JObject.Load(reader);
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (JsonException) { return false; }

            int removed = 0;
            foreach (string[] retired in RetiredSettingKeys)
            {
                if (root[retired[0]] is JObject section
                    && section.Remove(retired[1]))
                    removed++;
            }
            if (removed == 0) return false;

            try
            {
                using (var writer = new JsonTextWriter(
                    File.CreateText(configFilePath)))
                {
                    // POptions.WriteSettings uses the ConfigFile attribute's
                    // IndentOutput, which this type leaves at its default.
                    writer.Formatting = Formatting.None;
                    root.WriteTo(writer);
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (JsonException) { return false; }

            return true;
        }

        public IEnumerable<IOptionsEntry> CreateOptions()
        {
            return new List<IOptionsEntry>();
        }

        public void OnOptionsChanged()
        {
            Instance = this;
        }
    }

    [Serializable]
    public class HostSettings
    {
        [JsonProperty] public int NetworkTransport { get; set; } = 0;
        [JsonProperty] public int MaxLobbySize { get; set; } = 4;
        [JsonProperty] public int MaxMessagesPerPoll { get; set; } = 128;
        [JsonProperty] public int TimeoutSeconds { get; set; } = 30;

        [JsonProperty] public LanSettings LanSettings { get; set; } = new LanSettings();
        [JsonProperty] public LobbySettings Lobby { get; set; } = new LobbySettings();

    }

    [Serializable]
    public class ClientSettings
    {
        [JsonProperty] public int MaxMessagesPerPoll { get; set; } = 16;
        [JsonProperty] public LanSettings LanSettings { get; set; } = new LanSettings();
        [JsonProperty] public int TimeoutSeconds { get; set; } = 30;
        [JsonProperty] public bool ChatWindowPositionSaved { get; set; } = false;
        [JsonProperty] public float ChatPositionX { get; set; } = 0;
        [JsonProperty] public float ChatPositionY { get; set; } = 250;
        [JsonProperty] public float ChatWidth { get; set; } = 400;
        [JsonProperty] public float ChatHeight { get; set; } = 230;
        [JsonProperty] public bool ChatWindowExpanded { get; set; } = true;
    }

    [Serializable]
    public class LobbySettings
    {
        [JsonProperty] public bool IsPrivate { get; set; } = false;
        [JsonProperty] public bool RequirePassword { get; set; } = false;
        [JsonProperty] public string PasswordHash { get; set; } = "";
        [JsonProperty] public string LobbyName { get; set; } = "";
        [JsonProperty] public string Region { get; set; } = "";
    }

    [Serializable]
    public class LanSettings
    {
        [JsonProperty] public string Ip { get; set; } = "127.0.0.1";
        [JsonProperty] public int Port { get; set; } = 8080;
    }

}
