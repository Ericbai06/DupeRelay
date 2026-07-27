using System;
using System.IO;
using System.Runtime.Serialization;
using HarmonyLib;
using KSerialization;
using ONI_Together.Misc;
using ONI_Together.Networking.Packets.Core;

namespace ONI_Together.Networking.Determinism
{
	[SerializationConfig(MemberSerialization.OptIn)]
	public sealed class DeterministicSaveState : KMonoBehaviour
	{
		[Serialize]
		private byte[] _baselinePayload = Array.Empty<byte>();

		[OnSerializing]
		private void Capture()
		{
			if (!MultiplayerSession.IsTransportHost || !DeterministicSimulation.Active
			    || DeterministicSimulation.IsDesynced)
			{
				_baselinePayload = Array.Empty<byte>();
				return;
			}
			DeterministicBaseline baseline = DeterministicSimulation.CaptureBaseline();
			var packet = DeterministicBaselinePacket.Create(1, baseline);
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				packet.Serialize(writer);
			_baselinePayload = stream.ToArray();
		}

		internal bool TryRestore(out DeterministicBaseline baseline)
		{
			baseline = default;
			if (_baselinePayload == null || _baselinePayload.Length == 0)
				return false;
			try
			{
				using var stream = new MemoryStream(_baselinePayload, writable: false);
				using var reader = new BinaryReader(stream);
				var packet = new DeterministicBaselinePacket();
				packet.Deserialize(reader);
				if (stream.Position != stream.Length)
					return false;
				baseline = packet.ToBaseline();
				return baseline.IsValid;
			}
			catch (Exception)
			{
				return false;
			}
		}

		internal static bool TryRestoreCurrent(out DeterministicBaseline baseline)
		{
			baseline = default;
			return SaveGame.Instance != null
			       && SaveGame.Instance.GetComponent<DeterministicSaveState>() is { } state
			       && state.TryRestore(out baseline);
		}
	}

	[HarmonyPatch(typeof(SaveGame), "OnPrefabInit")]
	internal static class DeterministicSaveStateRegistrationPatch
	{
		private static void Prefix(SaveGame __instance)
		{
			SaveLoadRoot root = __instance.GetComponent<SaveLoadRoot>();
			root?.TryDeclareOptionalComponent<DeterministicSaveState>();
			__instance.gameObject.AddOrGet<DeterministicSaveState>();
		}
	}

	[HarmonyPatch(
		typeof(SaveLoader), nameof(SaveLoader.Save),
		typeof(string), typeof(bool), typeof(bool))]
	internal static class DeterministicSaveDeferralPatch
	{
		private static bool Prefix(
			SaveLoader __instance, string filename,
			bool isAutoSave, bool updateSavePointer,
			ref string __result)
		{
			if (!DeterministicSimulation.ControlsSimulation
			    || DeterministicSaveCoordinator.IsExecuting)
				return true;
			__result = filename;
			if (!MultiplayerSession.IsTransportHost)
				return false;
			if (!DeterministicSimulation.IsSimulating
			    && !DeterministicBaselineReadiness.IsBusy)
				return true;
			DeterministicSaveCoordinator.Enqueue(
				__instance, filename, isAutoSave, updateSavePointer);
			return false;
		}
	}
}
