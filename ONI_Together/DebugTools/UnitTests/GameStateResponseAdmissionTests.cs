using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.Packets.Handshake;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class GameStateResponseAdmissionTests
	{
		[UnitTest(
			name: "Host state response dispatches fresh admission and rejects stale generations",
			category: "Networking")]
		internal static UnitTestResult
			FreshAcceptedResponseDispatchesAndStaleResponsesDoNot()
		{
			FieldInfo last = AccessTools.Field(
				typeof(GameStateRequestPacket),
				"_lastAdmissionGeneration");
			long original = (long)last.GetValue(null);
			try
			{
				last.SetValue(null, 0L);
				bool fresh =
					GameStateRequestPacket.ShouldDispatchStateResponse(
						protocolAccepted: true,
						protocolCompatible: true,
						admissionGeneration: 8);
				bool duplicate =
					GameStateRequestPacket.ShouldDispatchStateResponse(
						protocolAccepted: true,
						protocolCompatible: true,
						admissionGeneration: 8);
				bool older =
					GameStateRequestPacket.ShouldDispatchStateResponse(
						protocolAccepted: true,
						protocolCompatible: true,
						admissionGeneration: 7);
				bool newer =
					GameStateRequestPacket.ShouldDispatchStateResponse(
						protocolAccepted: true,
						protocolCompatible: true,
						admissionGeneration: 9);

				return fresh && !duplicate && !older && newer
					? UnitTestResult.Pass(
						"Only a strictly newer compatible accepted host response reaches the client mutation path")
					: UnitTestResult.Fail(
						$"Host response generation guard drifted: fresh="
						+ $"{fresh},duplicate={duplicate},older={older},"
						+ $"newer={newer}");
			}
			finally
			{
				last.SetValue(null, original);
			}
		}

		[UnitTest(
			name: "Host rejection response bypasses accepted-generation suppression",
			category: "Networking")]
		internal static UnitTestResult
			RejectionAndCompatibilityFailureStillReachClientHandler()
		{
			FieldInfo last = AccessTools.Field(
				typeof(GameStateRequestPacket),
				"_lastAdmissionGeneration");
			long original = (long)last.GetValue(null);
			try
			{
				last.SetValue(null, 12L);
				bool rejection =
					GameStateRequestPacket.ShouldDispatchStateResponse(
						protocolAccepted: false,
						protocolCompatible: false,
						admissionGeneration: 0);
				bool incompatible =
					GameStateRequestPacket.ShouldDispatchStateResponse(
						protocolAccepted: true,
						protocolCompatible: false,
						admissionGeneration: 0);
				bool acceptedDuplicate =
					GameStateRequestPacket.ShouldDispatchStateResponse(
						protocolAccepted: true,
						protocolCompatible: true,
						admissionGeneration: 12);

				return rejection && incompatible && !acceptedDuplicate
					? UnitTestResult.Pass(
						"Host rejection and mismatch responses reach the terminal client handler without advancing accepted admission state")
					: UnitTestResult.Fail(
						$"Host rejection dispatch drifted: rejection="
						+ $"{rejection},incompatible={incompatible},"
						+ $"acceptedDuplicate={acceptedDuplicate}");
			}
			finally
			{
				last.SetValue(null, original);
			}
		}

		[UnitTest(
			name: "Host response consumer retains accepted callback after generation guard",
			category: "Networking")]
		internal static UnitTestResult
			ConsumeStateResponseReachesGuardAndClientMutation()
		{
			MethodInfo consume = AccessTools.Method(
				typeof(GameStateRequestPacket),
				"ConsumeStateResponse");
			MethodInfo guard = AccessTools.Method(
				typeof(GameStateRequestPacket),
				nameof(GameStateRequestPacket.ShouldDispatchStateResponse));
			MethodInfo apply = AccessTools.Method(
				typeof(GameClient),
				nameof(GameClient.OnHostResponseReceived));
			bool exact =
				consume != null
				&& guard != null
				&& apply != null
				&& ReflectionExecutionGraph.Reaches(consume, guard)
				&& ReflectionExecutionGraph.Reaches(consume, apply);
			return exact
				? UnitTestResult.Pass(
					"The accepted response guard still flows to GameClient.OnHostResponseReceived")
				: UnitTestResult.Fail(
					"ConsumeStateResponse no longer connects its generation guard to the client mutation callback");
		}

		[UnitTest(
			name: "Handshake canonical reconnect has one proof-bearing rebind path",
			category: "Networking")]
		internal static UnitTestResult
			CanonicalReconnectNeverFallsBackThroughAdmissionCancellation()
		{
			MethodInfo handle = AccessTools.Method(
				typeof(GameStateRequestPacket), "HandleHostRequest");
			MethodInfo proofHandler = AccessTools.Method(
				typeof(GameStateRequestPacket),
				"TryHandleCanonicalReloadReconnect");
			MethodInfo classify = AccessTools.Method(
				typeof(ReadyManager),
				nameof(ReadyManager.TryGetCanonicalPeerKey));
			MethodInfo proofBearingRebind = AccessTools.Method(
				typeof(ReadyManager),
				nameof(ReadyManager.TryRebindCanonicalReloadPeer));
			MethodInfo genericTransfer = AccessTools.Method(
				typeof(ReadyManager),
				nameof(ReadyManager.TransferSyncBarrierClient));
			MethodInfo legacyPreflight = AccessTools.Method(
				typeof(ReadyManager),
				"TryPreflightCanonicalReconnectRebind");
			MethodInfo legacyCommit = AccessTools.Method(
				typeof(ReadyManager),
				"CommitCanonicalReconnectRebind");
			MethodInfo joinerTransfer = AccessTools.Method(
				typeof(CanonicalJoinPointCoordinator),
				nameof(CanonicalJoinPointCoordinator
					.TryTransferCommittedLoadingClient));
			MethodInfo admissionCommit = AccessTools.Method(
				typeof(CanonicalJoinPointCoordinator),
				nameof(CanonicalJoinPointCoordinator
					.TryCommitPlannedLoadingClient));
			MethodInfo cancel = AccessTools.Method(
				typeof(CanonicalJoinPointCoordinator),
				nameof(CanonicalJoinPointCoordinator
					.TryCancelUnpublishedPlan));
			bool exact =
				handle != null
				&& proofHandler != null
				&& proofBearingRebind != null
				&& genericTransfer != null
				&& ReflectionExecutionGraph.Reaches(handle, classify)
				&& ReflectionExecutionGraph.Reaches(
					handle, proofHandler)
				&& ReflectionExecutionGraph.Reaches(
					proofHandler, proofBearingRebind)
				&& ReflectionExecutionGraph.Reaches(
					handle, joinerTransfer)
				&& ReflectionExecutionGraph.Reaches(
					handle, admissionCommit)
				&& !ReflectionExecutionGraph.Reaches(handle, cancel)
				&& (legacyPreflight == null
				    || !ReflectionExecutionGraph.Reaches(
					    handle, legacyPreflight)
				    && !ReflectionExecutionGraph.Reaches(
					    genericTransfer, legacyPreflight))
				&& (legacyCommit == null
				    || !ReflectionExecutionGraph.Reaches(
					    handle, legacyCommit)
				    && !ReflectionExecutionGraph.Reaches(
					    genericTransfer, legacyCommit));
			return exact
				? UnitTestResult.Pass(
					"Canonical peers can rotate only through the capability-bearing reconnect handler; generic loading transfer and observational admission cannot reach the legacy rebind")
				: UnitTestResult.Fail(
					"Canonical reconnect regained a legacy or proof-free rebind path");
		}

		[UnitTest(
			name: "Save request dispatch can only consume committed canonical admission",
			category: "Networking")]
		internal static UnitTestResult
			SaveRequestCannotPlanOrOpenLoadingBarrier()
		{
			MethodInfo dispatch = AccessTools.Method(
				typeof(SaveFileRequestPacket),
				nameof(SaveFileRequestPacket.OnDispatched));
			MethodInfo require = AccessTools.Method(
				typeof(CanonicalJoinPointCoordinator),
				nameof(CanonicalJoinPointCoordinator
					.TryRequireCommittedAdmission));
			MethodInfo plan = AccessTools.Method(
				typeof(CanonicalJoinPointCoordinator),
				nameof(CanonicalJoinPointCoordinator.PlanOrAttach));
			MethodInfo begin = AccessTools.Method(
				typeof(ReadyManager),
				nameof(ReadyManager.BeginSyncBarrier),
				new[] { typeof(ulong), typeof(long), typeof(bool) });
			bool exact =
				dispatch != null
				&& ReflectionExecutionGraph.Reaches(dispatch, require)
				&& !ReflectionExecutionGraph.Reaches(dispatch, plan)
				&& !ReflectionExecutionGraph.Reaches(dispatch, begin);
			return exact
				? UnitTestResult.Pass(
					"Raw save requests reach the committed-admission guard without planning a cut or opening Ready state")
				: UnitTestResult.Fail(
					"Save request dispatch regained a planning or Ready mutation path");
		}
	}
}
