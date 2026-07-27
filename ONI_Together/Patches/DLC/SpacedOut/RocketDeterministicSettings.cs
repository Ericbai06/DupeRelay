using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.DLC.SpacedOut;

namespace ONI_Together.Patches.DLC.SpacedOut
{
	internal static partial class RocketSettingsSync
	{
		internal static bool TryGetRocketTarget(
			RocketClusterDestinationSelector selector,
			out RocketModuleCluster module,
			out NetworkIdentity identity)
		{
			module = null;
			identity = null;
			CraftModuleInterface craft = selector?.GetComponent<CraftModuleInterface>();
			module = craft?.GetPrimaryPilotModule(out _);
			identity = module?.GetNetIdentity();
			return identity != null && identity.NetId != 0 && identity.LifecycleRevision != 0;
		}

		internal static bool TryCaptureByTarget(
			RocketSettingsPacketData target,
			out RocketSettingsPacketData settings)
		{
			settings = null;
			if (target == null
			    || !NetworkIdentityRegistry.TryGet(target.TargetNetId, out NetworkIdentity identity))
				return false;
			if (target.TargetKind == RocketSettingsTarget.ControlStation)
				return TryCapture(identity.GetComponent<RocketControlStation>(), out settings);
			RocketModuleCluster module = identity.GetComponent<RocketModuleCluster>();
			return TryCapture(
				module?.CraftInterface?.GetClusterDestinationSelector(), out settings);
		}

		internal static bool TryApplyRequestedSettings(RocketSettingsPacketData data)
		{
			if (!CanApplyRequestedSettings(data)
			    || !TryResolveIdentity(data, out NetworkIdentity identity))
				return false;
			if (data.TargetKind == RocketSettingsTarget.ControlStation)
				return ApplyRequestedStation(identity, data);

			RocketModuleCluster module = identity.GetComponent<RocketModuleCluster>();
			RocketClusterDestinationSelector selector =
				module?.CraftInterface?.GetClusterDestinationSelector();
			if (selector == null
			    || !TryResolveDestination(data, out AxialI destination, out LaunchPad pad))
				return false;
			SpacedOutSyncGuard.Run(() => ApplySelector(selector, data, destination, pad));
			return TryCapture(selector, out RocketSettingsPacketData current)
			       && SettingsSnapshotsMatch(data, current);
		}

		internal static bool CanApplyRequestedSettings(RocketSettingsPacketData data)
		{
			if (data == null || !data.IsWireValid()
			    || !TryResolveIdentity(data, out NetworkIdentity identity))
				return false;
			if (data.TargetKind == RocketSettingsTarget.ControlStation)
				return identity.GetComponent<RocketControlStation>() != null;
			RocketModuleCluster module = identity.GetComponent<RocketModuleCluster>();
			return module?.CraftInterface?.GetClusterDestinationSelector() != null
			       && TryResolveDestination(data, out _, out _);
		}

		private static bool ApplyRequestedStation(
			NetworkIdentity identity, RocketSettingsPacketData data)
		{
			RocketControlStation station = identity.GetComponent<RocketControlStation>();
			if (station == null)
				return false;
			if (station.RestrictWhenGrounded != data.RestrictWhenGrounded)
				SpacedOutSyncGuard.Run(
					() => station.RestrictWhenGrounded = data.RestrictWhenGrounded);
			return station.RestrictWhenGrounded == data.RestrictWhenGrounded;
		}

		private static bool TryResolveIdentity(
			RocketSettingsPacketData data, out NetworkIdentity identity)
		{
			identity = null;
			if (data?.TargetLifecycleRevision == 0
			    || !NetworkIdentityRegistry.TryGet(data.TargetNetId, out identity)
			    || identity == null || identity.LifecycleRevision != data.TargetLifecycleRevision)
				return false;
			return !NetworkIdentityRegistry.IsLifecycleTombstoned(data.TargetNetId)
			       && NetworkIdentityRegistry.GetLastLifecycleRevision(data.TargetNetId)
			       == data.TargetLifecycleRevision;
		}

		private static bool SettingsSnapshotsMatch(
			RocketSettingsPacketData expected, RocketSettingsPacketData actual)
		{
			if (expected.TargetKind == RocketSettingsTarget.ControlStation)
				return expected.RestrictWhenGrounded == actual.RestrictWhenGrounded;
			return expected.HasDestination == actual.HasDestination
			       && (!expected.HasDestination
			           || expected.DestinationQ == actual.DestinationQ
			           && expected.DestinationR == actual.DestinationR)
			       && expected.HasPad == actual.HasPad
			       && (!expected.HasPad || expected.PadNetId == actual.PadNetId)
			       && expected.Repeat == actual.Repeat;
		}
	}
}
