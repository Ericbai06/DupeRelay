using System;
using System.IO;
using System.Text.RegularExpressions;
using ONI_Together.Diagnostics;
using Shared.Helpers;
using Shared.Profiling;
using Steamworks;
using UnityEngine;
using YamlDotNet.RepresentationModel;
using Version = System.Version;

namespace ONI_Together.ModUpdater
{
    public static class Updater
    {
        private static readonly PublishedFileId_t WORKSHOP_ID = new PublishedFileId_t(3768243603);
        public static string CURRENT_VERSION { get; private set; }
        public static string WORKSHOP_VERSION { get; private set; }

        public static void CheckForUpdate()
        {
            using var _ = Profiler.Scope();

            CURRENT_VERSION = GetVersion();

            if (!SteamManager.Initialized)
            {
                ProductionLog.LogError("[Updater] Steam is not initialized.");
                return;
            }

            UGCQueryHandle_t queryHandle = SteamUGC.CreateQueryUGCDetailsRequest(new PublishedFileId_t[] { WORKSHOP_ID }, 1);
            SteamUGC.SetReturnLongDescription(queryHandle, true);
            SteamAPICall_t apiCall = SteamUGC.SendQueryUGCRequest(queryHandle);
            CallResult<SteamUGCQueryCompleted_t> result = CallResult<SteamUGCQueryCompleted_t>.Create(OnUGCQueryCompleted);
            result.Set(apiCall);

            ProductionLog.Log("[Updater] Sent workshop query for update check.");
        }

        private static void OnUGCQueryCompleted(SteamUGCQueryCompleted_t data, bool bIOFailure)
        {
            using var _ = Profiler.Scope();

            if (bIOFailure || data.m_eResult != EResult.k_EResultOK)
            {
                ProductionLog.LogError("[Updater] Workshop query failed!");
                return;
            }

            SteamUGCDetails_t details;
            bool ok = SteamUGC.GetQueryUGCResult(data.m_handle, 0, out details);

            if (!ok)
            {
                ProductionLog.LogError("[Updater] Failed to get UGC result.");
                return;
            }

            System.DateTime workshopUpdated = System.DateTimeOffset.FromUnixTimeSeconds(details.m_rtimeUpdated).UtcDateTime;

            ProductionLog.Log($"[Updater] Workshop last updated at {workshopUpdated.ToLocalTime()}");
            WORKSHOP_VERSION = GetWorkshopVersion(details.m_rgchDescription);
            CompareLocalModVersion(details.m_nPublishedFileId.m_PublishedFileId, workshopUpdated);
        }

        private static void CompareLocalModVersion(ulong fileId, System.DateTime workshopUpdated)
        {
            using var _ = Profiler.Scope();

            string SteamPath = Path.Combine(KMod.Manager.GetDirectory(), "Steam");
            string localPath = Path.Combine(SteamPath, fileId.ToString());
            if (!Directory.Exists(localPath))
            {
                // Just in case
                Debug.LogWarning("[Updater] Local mod folder not found. It may not be installed.");
                return;
            }

            System.DateTime localModTime = Directory.GetLastWriteTimeUtc(localPath);

            Version localVer = new Version(CURRENT_VERSION);
            Version workshopVer = new Version(WORKSHOP_VERSION);

            // Workshop has been update since the last time we updated the mod
            if (workshopUpdated > localModTime)
            {
                ProductionLog.Log("[Updater] Update available based on workshop timestamp!");
                OnUpdateAvailable();
            }
            // The mod has attempted to update since the workshop was updated but the versions are still mismatched (in theory these should ALWAYS be less then the workshop version)
            else if (localVer < workshopVer)
            {
                ProductionLog.Log("[Updater] Version mismatch found! Local: " + localVer + " | Workshop: " + workshopVer);
                OnUpdateAvailable();
            }
            else
            {
                ProductionLog.Log("[Updater] Mod is up to date.");
            }
        }

        public static string GetVersion()
        {
            using var _ = Profiler.Scope();

			string rawVersion = GetFullVersion();
			var match = Regex.Match(rawVersion, @"(?<ver>\d+(\.\d+){1,2})");
			return match.Success ? match.Groups["ver"].Value : rawVersion;
		}

		public static string GetFullVersion()
		{
			using var _ = Profiler.Scope();

            try
            {
                string path = Path.Combine(Path.GetDirectoryName(typeof(Updater).Assembly.Location), "mod_info.yaml");
                if (!File.Exists(path))
                {
                    Debug.LogWarning("[Updater] mod_info.yaml not found.");
                    return "Unknown";
                }

                var yaml = new YamlStream();
                using (var reader = new StreamReader(path))
                {
                    yaml.Load(reader);
                    var root = (YamlMappingNode)yaml.Documents[0].RootNode;
                    var versionNode = root.Children[new YamlScalarNode("version")];

					string version = versionNode.ToString().Trim();
					ProductionLog.Log($"[Updater] Current Version: {version}");
					return version;
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[Updater] Failed to load mod version: {e}");
                return "Unknown";
            }
        }

        public static string GetWorkshopVersion(string description)
        {
            using var _ = Profiler.Scope();

            if (string.IsNullOrEmpty(description))
                return "Unknown";

            var match = Regex.Match(
                description,
                @"Current Stage:\s*v(?<version>[0-9]+(\.[0-9]+)*)",
                RegexOptions.IgnoreCase
            );

            if (!match.Success)
            {
                ProductionLog.LogWarning("[Updater] Failed to parse workshop version.");
                return "Unknown";
            }

            string version = match.Groups["version"].Value;

            ProductionLog.Log($"[Updater] Workshop Version: {version}");
            return version;
        }

        public static void OnUpdateAvailable()
        {
            using var _ = Profiler.Scope();

            string mod_updater_workshop_url = "https://steamcommunity.com/sharedfiles/filedetails/?id=2018291283";
           // DialogUtil.CreateConfirmDialogFrontend(STRINGS.UI.MP_SCREEN.UPDATER.MOD_UPDATE_TITLE, string.Format(STRINGS.UI.MP_SCREEN.UPDATER.MOD_UPDATE_TEXT, WORKSHOP_VERSION, CURRENT_VERSION, mod_updater_workshop_url));
        }
    }
}
