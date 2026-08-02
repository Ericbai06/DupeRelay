using HarmonyLib;
using Klei;
using ONI_Together;
using ONI_Together.Diagnostics;
using ONI_Together.Menus;
using ONI_Together.Misc;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Networking.Determinism;
using Steamworks;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Shared.Profiling;
using UnityEngine;

public static partial class SaveHelper
{
	private const string MultiplayerStaticId = "ONI_Together";
	private static INativeWorldLoadPort _nativeWorldLoads;
	private static ISnapshotArtifactPort _snapshotArtifacts;

	internal static void ConfigureGameBridge(
		INativeWorldLoadPort nativeWorldLoads,
		ISnapshotArtifactPort snapshotArtifacts)
	{
		if (_nativeWorldLoads != null || _snapshotArtifacts != null)
			throw new InvalidOperationException(
				"SaveHelper GameBridge ports are already configured.");
		_nativeWorldLoads = nativeWorldLoads
			?? throw new ArgumentNullException(nameof(nativeWorldLoads));
		_snapshotArtifacts = snapshotArtifacts
			?? throw new ArgumentNullException(nameof(snapshotArtifacts));
	}

	public static void ShowMessageAndReturnToMainMenu(string msg)
	{
		using var _ = Profiler.Scope();

		CoroutineRunner.RunOne(ShowMessageAndReturnToTitle(msg));
	}

	private static IEnumerator ShowMessageAndReturnToTitle(string msg = null)
	{
		using var profilerScope = Profiler.Scope();
		// This is stupid
		try
		{
			if (msg == null)
			{
				msg = ONI_Together.STRINGS.UI.MP_OVERLAY.CLIENT.MENU_LOST_CONNECTION;
			}

			MultiplayerOverlay.Show(msg);
		}
		catch (Exception e)
		{
			ProductionLog.LogWarning(
				$"Could not show the return-to-menu message: "
				+ $"{e.GetType().Name}: {e.Message}");
			MultiplayerOverlay.Close();
		}

		yield return new WaitForSeconds(5);

		try
		{
			MultiplayerOverlay.Close();
		}
		catch (Exception e)
		{
			ProductionLog.LogWarning(
				$"Return-to-menu cleanup failed: "
				+ $"{e.GetType().Name}: {e.Message}");
			MultiplayerOverlay.Close();
		}
		Utils.RequestReturnToFrontend();
	}


	[HarmonyPatch(typeof(KMod.Manager), nameof(KMod.Manager.Install))]
	public class Manager_Install_Patch
	{
		public static void Postfix(KMod.Mod mod)
		{
			using var _ = Profiler.Scope();

			if (mod.label.distribution_platform != KMod.Label.DistributionPlatform.Steam
			|| !ulong.TryParse(mod.label.id, out var localId))
				return;

			RefreshMissingModList();
		}
	}

	static void RefreshMissingModList()
	{
		using var _ = Profiler.Scope();

		var mng = Global.Instance.modManager;
		foreach (var mod in Global.Instance.modManager.mods)
		{
			if (mod.label.distribution_platform != KMod.Label.DistributionPlatform.Steam
			|| !ulong.TryParse(mod.label.id, out var localId))
				continue;
			if (MissingModIds.Contains(localId) && mod.status == KMod.Mod.Status.Installed)
			{
				MissingModIds.Remove(localId);
				ProductionLog.Log("enabling freshly installed mod " + mod.title + ", remaining missing mods: " + MissingModIds.Count);
				mod.SetEnabledForActiveDlc(true);
			}
		}
		mng.Save();
		if (!MissingModIds.Any())
		{
			App.instance.Restart();
		}
	}

	static HashSet<ulong> MissingModIds = [];
	internal static void SyncModsAndRestart(HashSet<ulong> notEnabled, HashSet<ulong> notDisabled, HashSet<ulong> missingMods)
	{
		using var _ = Profiler.Scope();

		var mng = Global.Instance.modManager;
		foreach (var mod in Global.Instance.modManager.mods)
		{
			if (mod.label.distribution_platform != KMod.Label.DistributionPlatform.Steam
			|| !ulong.TryParse(mod.label.id, out var localId))
				continue;
			if (notDisabled.Contains(localId))
				mod.SetEnabledForActiveDlc(false);
			else if (notEnabled.Contains(localId))
				mod.SetEnabledForActiveDlc(true);
		}
		MissingModIds = missingMods;
		mng.Save();
		if (!MissingModIds.Any())
			App.instance.Restart();
		SubToAllMissing();
	}
	public static void SubToAllMissing()
	{
		using var _ = Profiler.Scope();

		Global.Instance.StartCoroutine(DelayedSubscription());
	}

	static void SubToMissing(ulong steamID)
	{
		using var _ = Profiler.Scope();

		SteamUGC.SubscribeItem(new PublishedFileId_t(steamID));
	}
	static IEnumerator DelayedSubscription()
	{
		using var _ = Profiler.Scope();

		float modsToSub = MissingModIds.Count;
		float waitingDelay = Mathf.Clamp(15f / modsToSub, 0.05f, 0.5f);

		foreach (ulong id in MissingModIds)
		{
			SubToMissing(id);
			yield return new WaitForSeconds(waitingDelay);
		}
	}


	static StringBuilder sb = new();
	public static bool SteamModListSynced(List<ulong> steamMods, out HashSet<ulong> toEnable, out HashSet<ulong> toDisable, out HashSet<ulong> missingMods)
	{
		using var _ = Profiler.Scope();

		//response = null;
		//return true;
		sb.Clear();

		HashSet<ulong> modsToBeActive = steamMods.ToHashSet();
		HashSet<ulong> currentlyActiveSteamMods = [];
		toEnable = [];
		toDisable = [];
		int diffCount = 0;


		foreach (var mod in Global.Instance.modManager.mods)
		{
			if (mod.label.distribution_platform != KMod.Label.DistributionPlatform.Steam
			|| !ulong.TryParse(mod.label.id, out var localId))
				continue;

			bool isCurrentlyActive = mod.IsEnabledForActiveDlc();
			if (modsToBeActive.Contains(localId) != isCurrentlyActive)
			{
				diffCount++;
				ProductionLog.Log("mod " + mod.title + " is different from host, it should be: " + (isCurrentlyActive ? "disabled" : "enabled"));

				if (isCurrentlyActive)
					toDisable.Add(localId);
				else
					toEnable.Add(localId);
			}
			modsToBeActive.Remove(localId);
		}
		missingMods = [.. modsToBeActive];


		return diffCount == 0 && missingMods.Count == 0;
	}

	public static List<string> GetActiveModFingerprints()
	{
		using var _ = Profiler.Scope();

		var fingerprints = new List<string>();
		int loadOrder = 0;
		foreach (KMod.Mod mod in Global.Instance.modManager.mods)
		{
			if (!mod.IsEnabledForActiveDlc()
			    || string.Equals(mod.staticID, MultiplayerStaticId, StringComparison.Ordinal))
			{
				continue;
			}

			string platform = Convert.ToString((int)mod.label.distribution_platform, CultureInfo.InvariantCulture);
			string version = Convert.ToString(mod.label.version, CultureInfo.InvariantCulture);
			string contentPath = mod.ContentPath;
			string contentHash = ComputeCachedDirectoryHash(contentPath);
			string configHash = ComputeCachedDirectoryHash(
				ProtocolCompatibility.GetModConfigDirectory(contentPath, mod.staticID));
			fingerprints.Add(ProtocolCompatibility.ComposeModFingerprint(
				loadOrder++, mod.staticID, platform, mod.label.id, version, contentHash, configHash));
		}

		return fingerprints;
	}

	public static bool ActiveModFingerprintsMatch(
		IEnumerable<string> hostFingerprints,
		out HashSet<string> missingLocally,
		out HashSet<string> extraLocally)
	{
		using var _ = Profiler.Scope();

		var host = new HashSet<string>(hostFingerprints ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
		var local = new HashSet<string>(GetActiveModFingerprints(), StringComparer.Ordinal);
		missingLocally = new HashSet<string>(host, StringComparer.Ordinal);
		missingLocally.ExceptWith(local);
		extraLocally = new HashSet<string>(local, StringComparer.Ordinal);
		extraLocally.ExceptWith(host);
		return missingLocally.Count == 0 && extraLocally.Count == 0;
	}


	public static bool SavegameDlcListValid(IEnumerable<string> dlcIds, out string errorMsg)
	{
		using var _ = Profiler.Scope();

		List<string> activeDlcList = DlcManager.GetActiveDLCIds();
		if (SimulationDlcSetsMatch(
		    activeDlcList, dlcIds, out HashSet<string> activeDlcIds, out HashSet<string> saveDlcIds))
		{
			errorMsg = string.Empty;
			return true;
		}

		ProductionLog.LogWarning(
			$"[SaveHelper] Simulation DLC mismatch: save={string.Join(",", saveDlcIds)}, active={string.Join(",", activeDlcIds)}");
		errorMsg = "Active simulation DLCs must exactly match the server save.\n"
		           + "Server save: " + string.Join(", ", saveDlcIds.Select(DlcManager.GetDlcTitleNoFormatting)) + "\n"
		           + "Client active: " + string.Join(", ", activeDlcIds.Select(DlcManager.GetDlcTitleNoFormatting));
		return false;
	}

	public static bool SavegameDlcListValid(byte[] saveBytes, out string errorMsg)
	{
		using var _ = Profiler.Scope();

		errorMsg = null;
		IReader reader = new FastReader(saveBytes);
		//read the gameInfo to advance the filereader
		SaveGame.GameInfo gameInfo = SaveGame.GetHeader(reader, out SaveGame.Header header, "MP-Mod-Server-Save");
		///check if all dlcs of the savegame are currently active


		return SavegameDlcListValid(gameInfo.dlcIds, out errorMsg);
	}

	public static string WorldName
	{
		get => RequireSnapshotArtifacts().ActiveArtifactId;
	}

	/// <summary>
	/// Writes a save whose serialized deterministic payload is the immutable
	/// baseline already captured at the canonical cut. The save callback must
	/// consume that exact generation or the operation fails closed.
	/// </summary>
	internal static byte[] GetWorldSave(
		CanonicalEpochGeneration canonicalCaptureGeneration,
		DeterministicBaseline canonicalBaseline)
	{
		using var _ = Profiler.Scope();
		if (!DeterministicSaveState.TryBeginCanonicalCapture(
			    canonicalCaptureGeneration.Value,
			    canonicalBaseline,
			    out string beginFailure))
			throw new InvalidOperationException(beginFailure);

		bool captureOpen = true;
		try
		{
			SnapshotArtifact artifact = RequireSnapshotArtifacts().Capture(
				new SnapshotCaptureRequest(WorldName, canonicalCaptureGeneration));
			bool closed = DeterministicSaveState.TryEndCanonicalCapture(
				canonicalCaptureGeneration.Value,
				requireConsumed: true,
				out string closeFailure);
			captureOpen = false;
			if (!closed)
				throw new InvalidOperationException(closeFailure);
			return artifact.ToArray();
		}
		finally
		{
			if (captureOpen)
			{
				if (!DeterministicSaveState.TryEndCanonicalCapture(
					    canonicalCaptureGeneration.Value,
					    requireConsumed: false,
					    out string cleanupFailure))
					ProductionLog.LogWarning(
						$"[SaveHelper] Could not close canonical capture "
						+ $"{canonicalCaptureGeneration}: {cleanupFailure}");
			}
		}
	}

	private static ISnapshotArtifactPort RequireSnapshotArtifacts()
		=> _snapshotArtifacts ?? throw new InvalidOperationException(
			"Snapshot artifact GameBridge port is not configured.");

}
