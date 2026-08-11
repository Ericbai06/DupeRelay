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
			ISessionActivationPort sessionActivation,
			IReadOnlyQueryPort queryPort)
		{
			DebugRuntimeDependencies.InstallIntentPort(intentPort);
			DebugRuntimeDependencies.InstallSessionActivation(sessionActivation);
			// Missed when the other two were installed, which is why
			// `query replay` answered runtime_unavailable for the life of the
			// project. It reports the applied receipt both sides of a join
			// argue about.
			DebugRuntimeDependencies.InstallQueryPort(queryPort);
		}

		static partial void ResetOptionalRuntimeDiagnostics()
			=> DebugRuntimeDependencies.Reset();
	}
}
#endif
