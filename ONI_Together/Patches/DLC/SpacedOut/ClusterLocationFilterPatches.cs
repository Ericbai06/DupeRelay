using System.Collections.Generic;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.DLC.SpacedOut;

namespace ONI_Together.Patches.DLC.SpacedOut
{
	internal static class ClusterLocationFilterSync
	{
		internal static bool TryCapture(
			LogicClusterLocationSensor sensor,
			out ClusterLocationFilterPacketData data)
		{
			data = null;
			int targetNetId = sensor?.GetNetIdentity()?.NetId ?? 0;
			List<AxialI> locations = GetLocations(sensor);
			if (targetNetId == 0 || locations == null)
				return false;

			data = new ClusterLocationFilterPacketData
			{
				TargetNetId = targetNetId,
				ActiveInSpace = sensor.ActiveInSpace,
				ActiveLocations = Canonicalize(locations)
			};
			return data.IsWireValid();
		}

		internal static bool TryApply(ClusterLocationFilterPacketData data)
		{
			if (data == null || !data.IsWireValid() ||
			    !NetworkIdentityRegistry.TryGetComponent(data.TargetNetId, out LogicClusterLocationSensor sensor) ||
			    sensor == null || ClusterGrid.Instance == null)
				return false;

			foreach (AxialI location in data.ActiveLocations)
			{
				if (!ClusterGrid.Instance.IsValidCell(location) ||
				    ClusterUtil.GetAsteroidWorldIdAtLocation(location) < 0)
					return false;
			}

			List<AxialI> current = GetLocations(sensor);
			if (current == null || !NeedsApply(sensor.ActiveInSpace, current, data))
				return current != null;

			var desired = new HashSet<AxialI>(data.ActiveLocations);
			var existing = new HashSet<AxialI>(current);
			SpacedOutSyncGuard.Run(() =>
			{
				foreach (AxialI location in current)
				{
					if (!desired.Contains(location))
						sensor.SetLocationEnabled(location, false);
				}
				foreach (AxialI location in data.ActiveLocations)
				{
					if (!existing.Contains(location))
						sensor.SetLocationEnabled(location, true);
				}
				if (sensor.ActiveInSpace != data.ActiveInSpace)
					sensor.SetSpaceEnabled(data.ActiveInSpace);
			});
			return true;
		}

		internal static bool NeedsApply(
			bool currentSpace,
			IReadOnlyCollection<AxialI> currentLocations,
			ClusterLocationFilterPacketData target)
		{
			if (currentSpace != target.ActiveInSpace || currentLocations.Count != target.ActiveLocations.Count)
				return true;
			var targetSet = new HashSet<AxialI>(target.ActiveLocations);
			foreach (AxialI location in currentLocations)
			{
				if (!targetSet.Contains(location))
					return true;
			}
			return false;
		}

		internal static List<AxialI> Canonicalize(IEnumerable<AxialI> locations)
		{
			var result = new List<AxialI>(new HashSet<AxialI>(locations));
			result.Sort((left, right) =>
			{
				int q = left.q.CompareTo(right.q);
				return q != 0 ? q : left.r.CompareTo(right.r);
			});
			return result;
		}

		internal static void Submit(ClusterLocationFilterPacketData data)
		{
			if (data?.IsWireValid() != true)
				return;
			var request = new ClusterLocationFilterRequestPacket(data);
			if (MultiplayerSession.IsTransportHost)
				DeterministicSimulation.ScheduleHostCommand(request);
			else
				PacketSender.SendToAllOtherPeers(request);
		}

		private static List<AxialI> GetLocations(LogicClusterLocationSensor sensor)
		{
			if (sensor == null)
				return null;
			List<AxialI> stored = Traverse.Create(sensor)
				.Field("activeLocations")
				.GetValue<List<AxialI>>();
			return stored == null ? null : new List<AxialI>(stored);
		}
	}

	[HarmonyPatch(typeof(LogicClusterLocationSensor), nameof(LogicClusterLocationSensor.SetLocationEnabled))]
	internal static class ClusterLocationEnabledPatch
	{
		internal static bool Prefix(LogicClusterLocationSensor __instance, AxialI location, bool setting)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			if (!ClusterLocationFilterSync.TryCapture(__instance, out ClusterLocationFilterPacketData data))
				return false;
			data.ActiveLocations.Remove(location);
			if (setting)
				data.ActiveLocations.Add(location);
			data.ActiveLocations = ClusterLocationFilterSync.Canonicalize(data.ActiveLocations);
			ClusterLocationFilterSync.Submit(data);
			return false;
		}
	}

	[HarmonyPatch(typeof(LogicClusterLocationSensor), nameof(LogicClusterLocationSensor.SetSpaceEnabled))]
	internal static class ClusterSpaceEnabledPatch
	{
		internal static bool Prefix(LogicClusterLocationSensor __instance, bool setting)
		{
			if (!DeterministicSimulation.ControlsSimulation || DeterministicSimulation.IsSimulating)
				return true;
			if (ClusterLocationFilterSync.TryCapture(__instance, out ClusterLocationFilterPacketData data))
			{
				data.ActiveInSpace = setting;
				ClusterLocationFilterSync.Submit(data);
			}
			return false;
		}
	}
}
