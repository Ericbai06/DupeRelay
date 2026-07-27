using System;
using System.Linq;
using ONI_Together.Networking;
using ONI_Together.Networking.Packets.Tools.Build;
using ONI_Together.Patches.ToolPatches.Build;

namespace ONI_Together.DebugTools
{
#if DEBUG
	public partial class DebugMenu
	{
		private const string NetworkBuildCommandPrefix = "build:";

		internal static bool TryParseNetworkBuildCommand(
			string command, out string prefabId, out int cell, out string materialTag)
		{
			prefabId = string.Empty;
			materialTag = string.Empty;
			cell = -1;
			if (string.IsNullOrWhiteSpace(command)
			    || !command.StartsWith(NetworkBuildCommandPrefix, StringComparison.Ordinal))
				return false;
			string[] parts = command.Split(':');
			if (parts.Length != 4 || !IsAutomationIdentifier(parts[1])
			    || !int.TryParse(parts[2], out cell) || !BuildRequestValidator.IsWireCell(cell)
			    || !IsAutomationIdentifier(parts[3]))
				return false;
			prefabId = parts[1];
			materialTag = parts[3];
			return true;
		}

		private static bool IsAutomationIdentifier(string value)
			=> !string.IsNullOrEmpty(value) && value.Length <= 128
			   && value.All(character => char.IsLetterOrDigit(character)
			      || character is '_' or '-');

		private static DebugCommandOutcome ExecuteNetworkBuild(
			string prefabId, int cell, string materialTag)
		{
			const string command = "build";
			if (!MultiplayerSession.IsHostInSession || !Grid.IsValidCell(cell))
				return DebugCommandOutcome.Fail(command, "active-host-and-valid-cell-required");
			if (!IsIntegrationMutationWindowOpen())
				return DebugCommandOutcome.Fail(command, "sync-checkpoint-active");
			if (HostBuildPolicyProvider.Current.InstantBuild)
				return DebugCommandOutcome.Fail(command, "non-instant-host-required");
			var request = new BuildRequest(
				BuildToolPatch.NextOperationId(), prefabId,
				new SinglePlacementGeometry(cell, Orientation.Neutral),
				new[] { materialTag }, BuildRequestValidator.DefaultFacade, 0, 5,
				(int)global::ObjectLayer.Building);
			AuthoritativeBuildExecutor.SetSessionEpoch(request.OperationId.SessionEpoch);
			if (!AuthoritativeBuildExecutor.Execute(request, new HostBuildPolicy(false),
				out BuildCommit publishedCommit, out BuildRejected rejection))
				return DebugCommandOutcome.Fail(command, rejection?.Message ?? "build-rejected");
			BuildPublisher.Publish(publishedCommit);
			PlacementOutcome publishedState = publishedCommit.Placements.FirstOrDefault();
			if (publishedState == null)
				return DebugCommandOutcome.Fail(command, "commit-empty");
			IntegrationScenarioEvidenceCore.Log(
				TypedEvidenceRuntimeContext.Create(
					scenario: "building-lifecycle", phase: "host-submit",
						revision: (long)publishedCommit.Revision.Value,
					target: new BuildingLifecycleTarget
					{
						Prefab = prefabId,
						Cell = publishedState.Cell,
						NetId = publishedState.NetId,
					},
					state: new BuildingLifecycleState
					{
						LifecycleRevision = (long)publishedCommit.Revision.Value,
						Queued = true,
						Completed = false,
					},
					entryId: "sync:c898f1c14a6f951b3ef66100"));
			return DebugCommandOutcome.Ok(
				command, $"prefab={prefabId};cell={cell};material={materialTag}");
		}

	}
#endif
}
