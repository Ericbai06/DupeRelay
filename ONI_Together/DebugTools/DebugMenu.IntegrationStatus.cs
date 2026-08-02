#if DEBUG
using System.Globalization;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.DebugTools
{
	public partial class DebugMenu
	{
		private static DebugCommandOutcome GetIntegrationStatus()
		{
			if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
					out RuntimeSessionStatus status))
			{
				return DebugCommandOutcome.Fail(
					"status", "p13-runtime-status-unavailable");
			}

			string reason = "role=" + DescribeRole(status.Role)
				+ ";live=" + status.IsLive.ToString().ToLowerInvariant()
				+ ";worldLoad=" + status.WorldLoad.Phase
				+ ";worldGeneration="
				+ DescribeGeneration(status.WorldLoad.CanonicalGeneration)
				+ ";clientBound=" + status.IsClientBound.ToString().ToLowerInvariant()
				+ ";clientEpoch=" + DescribeEpoch(status.ClientEpoch)
				+ ";clientGeneration="
				+ DescribeGeneration(status.ClientCanonicalGeneration)
				+ ";clientTerminal="
				+ status.IsClientTerminal.ToString().ToLowerInvariant()
				+ ";nativeMutationContext="
				+ (status.NativeMutationContext?.ToString() ?? "unbound");
			return status.IsLive
				? DebugCommandOutcome.Ok("status", reason)
				: DebugCommandOutcome.Fail("status", reason);
		}

		private static string DescribeRole(MultiplayerRuntimeRole? role)
			=> role?.ToString() ?? "unbound";

		private static string DescribeEpoch(
			ONI_Together.Multiplayer.Client.Session.ClientEpochState? epoch)
			=> epoch?.ToString() ?? "unbound";

		private static string DescribeGeneration(long? generation)
			=> generation.HasValue
				? generation.Value.ToString(CultureInfo.InvariantCulture)
				: "unbound";
	}
}
#endif
