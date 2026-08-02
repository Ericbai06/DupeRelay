using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Integration.Bootstrap;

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

		private static bool Prefix()
		{
			if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				    out RuntimeSessionStatus runtime))
				return true;
			if (!runtime.IsLive)
				return false;
			if (runtime.NativeMutationContext !=
			    NativeMutationContextKind.CommandExecution)
				throw new InvalidOperationException(
					"Template gameplay callback started outside authority execution.");
			return true;
		}
	}
}
