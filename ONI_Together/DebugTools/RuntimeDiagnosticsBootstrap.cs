#if DEBUG
using UnityEngine;

namespace ONI_Together
{
	internal static class RuntimeDiagnosticsBootstrap
	{
		internal static void Initialize()
		{
			Debug.Log("[U8-probe] RuntimeDiagnosticsBootstrap.Initialize entered.");
			DebugTools.DebugMenu.Init();
			Debug.Log("[U8-probe] RuntimeDiagnosticsBootstrap.Initialize completed.");
		}
	}
}
#endif
