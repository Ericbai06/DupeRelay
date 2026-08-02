#if DEBUG
using ONI_Together.DebugTools;
using ONI_Together.Multiplayer.Common.Control;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
	public static partial class MultiplayerRuntimeBootstrap
	{
		static partial void InstallOptionalRuntimeDiagnostics(
			IIntentPort intentPort)
			=> DebugRuntimeDependencies.InstallIntentPort(intentPort);

		static partial void ResetOptionalRuntimeDiagnostics()
			=> DebugRuntimeDependencies.Reset();
	}
}
#endif
