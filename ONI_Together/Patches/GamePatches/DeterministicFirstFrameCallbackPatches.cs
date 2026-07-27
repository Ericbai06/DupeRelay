using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch]
	internal static class DeterministicFirstFrameCallbackPatches
	{
		private static readonly Type[] Owners =
		{
			typeof(Conduit),
			typeof(LogicSwitch),
			typeof(LogicWire),
			typeof(SolidConduit),
			typeof(TravelTube),
			typeof(Wire),
		};

		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (Type owner in Owners)
			{
				MethodInfo method = AccessTools.Method(
					owner, "SetFirstFrameCallback");
				if (method != null)
					yield return method;
			}
		}

		private static bool Prefix(System.Action ffCb)
		{
			if (!DeterministicSimulation.ControlsSimulation)
				return true;
			if (!DeterministicSimulation.Active)
			{
				ffCb?.Invoke();
				return false;
			}
			if (!DeterministicSimulation.IsSimulating)
				throw new InvalidOperationException(
					"Template gameplay callback started outside deterministic tick");
			DeterministicFirstFrameCallbackScheduler.Start(ffCb);
			return false;
		}
	}
}
