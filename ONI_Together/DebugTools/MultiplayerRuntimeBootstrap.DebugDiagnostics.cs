#if DEBUG
using ONI_Together.DebugTools;
using ONI_Together.Multiplayer.Common.Control;
using ONI_Together.Multiplayer.Integration.Runtime;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
	public static partial class MultiplayerRuntimeBootstrap
	{
		static partial void InstallOptionalRuntimeDiagnostics(
			IIntentPort intentPort,
			ISessionActivationPort sessionActivation)
		{
			DebugRuntimeDependencies.InstallIntentPort(intentPort);
			DebugRuntimeDependencies.InstallSessionActivation(sessionActivation);
		}

		static partial void ResetOptionalRuntimeDiagnostics()
			=> DebugRuntimeDependencies.Reset();
	}
}
#endif
