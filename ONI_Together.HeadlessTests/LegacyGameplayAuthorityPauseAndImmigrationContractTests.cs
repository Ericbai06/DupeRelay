using System.Text.RegularExpressions;

namespace ONI_Together.HeadlessTests;

internal static partial class LegacyGameplayAuthorityContractTests
{
	private static readonly Regex FailedBarrierPauseScheduleRollsBack = new(
		@"if\s*\(\s*!pauseScheduled\s*\)\s*\{[\s\S]*?_syncBarrier\.Complete\s*\([^)]*\)\s*;[\s\S]*?return\s+false\s*;",
		RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static void EnsureSpeedChangesUseTheDeterministicTimeline(string root)
	{
		string speed = Read(root, "Networking/Packets/World/SpeedChangePacket.cs");
		string submit = MethodBody(speed, "SubmitLocalChange");
		True(submit.Contains("DeterministicSimulation.ScheduleHostCommand", StringComparison.Ordinal)
			&& submit.Contains("PacketSender.SendToHost", StringComparison.Ordinal)
			&& !submit.Contains("SendToAllOtherPeers", StringComparison.Ordinal)
			&& !submit.Contains("BroadcastAuthoritative", StringComparison.Ordinal)
			&& !submit.Contains("ApplySpeed", StringComparison.Ordinal),
			"speed changes must schedule at the host and relay client intent without host-local apply or direct broadcast");

		string dispatched = MethodBody(speed, "OnDispatched");
		True(dispatched.Contains("TryExecuteDeterministicTransition", StringComparison.Ordinal)
			&& dispatched.Contains("context.IsDeterministicCommand", StringComparison.Ordinal)
			&& !dispatched.Contains("context.SenderIsHost", StringComparison.Ordinal)
			&& !dispatched.Contains("TryAcceptAuthoritativeRevision", StringComparison.Ordinal)
			&& !dispatched.Contains("HandleClientRequest", StringComparison.Ordinal),
			"speed dispatch must pass the verified deterministic context into its transition executor");
		string transition = MethodBody(speed, "TryExecuteDeterministicTransition");
		True(transition.Contains("if (!isDeterministicCommand)", StringComparison.Ordinal)
			&& transition.Contains("Transition == BarrierTransition.None", StringComparison.Ordinal)
			&& transition.Contains("_deterministicBarrierLocked", StringComparison.Ordinal)
			&& transition.Contains("return false", StringComparison.Ordinal),
			"the speed transition executor must reject non-deterministic and locked ordinary commands before apply");
		True(!speed.Contains("_hostRevision", StringComparison.Ordinal)
			&& !speed.Contains("_lastAppliedRevision", StringComparison.Ordinal)
			&& !speed.Contains("BroadcastAuthoritative", StringComparison.Ordinal)
			&& !speed.Contains("SendToAllClients", StringComparison.Ordinal),
			"speed changes must not retain revisioned authoritative direct-broadcast transport");

		string clientAdmission = MethodBody(
			Read(root, "Networking/Determinism/DeterministicSimulation.cs"),
			"ScheduleClientCommand");
		True(AppearsBefore(clientAdmission, "packet is SpeedChangePacket", "return false")
			&& AppearsBefore(clientAdmission, "ReadyManager.HasActiveSyncBarrier", "return false")
			&& clientAdmission.Contains("SpeedChangePacket.CanApplyDuringSyncBarrier", StringComparison.Ordinal),
			"a client-origin normal speed command must be rejected before host timeline scheduling while the sync barrier is active");
	}

	private static void EnsureSyncBarrierPauseAuthorityRemainsClosed(string root)
	{
		string ready = Read(root, "Networking/ReadyManager.cs");
		string barrier = Read(root, "Networking/ReadyManager.SyncBarrier.cs");
		string begin = MethodBody(ready, "BeginSyncBarrier");
		True(begin.Contains("TryBeginSyncBarrier", StringComparison.Ordinal)
			&& begin.Contains("DeterministicSimulation.ScheduleHostCommand", StringComparison.Ordinal)
			&& !begin.Contains("SetPauseWithoutLocalPatch", StringComparison.Ordinal)
			&& !begin.Contains(".Pause(", StringComparison.Ordinal)
			&& !begin.Contains(".Unpause(", StringComparison.Ordinal),
			"the production barrier wrapper must inject deterministic scheduling without direct local pause or unpause");

		string domain = MethodBody(ready, "TryBeginSyncBarrier");
		True(domain.Contains("_syncBarrier.Add", StringComparison.Ordinal)
			&& domain.Contains("ScheduleBarrierPause", StringComparison.Ordinal)
			&& domain.Contains("schedulePause", StringComparison.Ordinal),
			"the barrier domain transition must add the client and queue a deterministic Paused command");
		True(FailedBarrierPauseScheduleRollsBack.IsMatch(domain),
			"a failed deterministic pause schedule must fail and remove the newly opened barrier");

		string snapshot = MethodBody(ready, "BeginSnapshotEpoch");
		True(snapshot.Contains("HasObservedBarrierPause", StringComparison.Ordinal)
			&& AppearsBefore(snapshot, "HasObservedBarrierPause", "MarkTransferStarted"),
			"snapshot transfer must wait until the host observes the deterministic barrier pause applied");
		True(AppearsBefore(domain, "_preBarrierSpeed", "ScheduleBarrierPause"),
			"a captured pre-barrier speed must precede the queued Paused command and snapshot start");

		string finish = MethodBody(barrier, "FinishSyncBarrierIfNeeded");
		True(finish.Contains("ScheduleHostCommand", StringComparison.Ordinal)
			&& finish.Contains("_preBarrierSpeed", StringComparison.Ordinal)
			&& !finish.Contains("SetPauseWithoutLocalPatch", StringComparison.Ordinal)
			&& !finish.Contains(".Pause(", StringComparison.Ordinal)
			&& !finish.Contains(".Unpause(", StringComparison.Ordinal),
			"barrier completion must schedule the captured pre-barrier speed without direct local unpause");
	}

	private static void EnsureLocalSpeedControlsRemainDeterministic(string root)
	{
		string patch = Read(root, "Patches/World/SpeedControlPatch.cs");
		foreach (string prefix in new[] { "SetSpeed_Prefix", "TogglePause_Prefix", "Unpause_Prefix" })
			True(patch.Contains($"{prefix}(", StringComparison.Ordinal)
				&& patch.Contains("CaptureOrPassThrough", StringComparison.Ordinal),
				$"{prefix} must route through the shared Prefix capture boundary");
		string capture = MethodBody(patch, "CaptureOrPassThrough");
		True(capture.Contains("SpeedChangePacket.SubmitLocalChange", StringComparison.Ordinal)
			&& capture.Contains("return false", StringComparison.Ordinal),
			"the shared Prefix capture boundary must schedule intent and block local execution");
		True(!patch.Contains("HarmonyPostfix", StringComparison.Ordinal),
			"SpeedControlScreen mutation capture must not retain Postfix local-apply paths");

		string utils = MethodBody(Read(root, "Misc/Utils.cs"), "PauseSimOnPlayerLeft");
		True(utils.Contains("ScheduleHostCommand", StringComparison.Ordinal)
			&& utils.Contains("SpeedChangePacket.SpeedState.Paused", StringComparison.Ordinal)
			&& !utils.Contains("TogglePause", StringComparison.Ordinal),
			"player-left pause must schedule deterministic Paused instead of toggling local speed");

		string dialog = MethodBody(Read(root, "UI/lib/FUI/FDialog.cs"), "OnShow");
		True(dialog.Contains("MultiplayerSession.InSession", StringComparison.Ordinal),
			"FDialog must reject multiplayer local pause and unpause");
	}

	private static void EnsureNativeSimulationAndPrintingPodRemainPeerDeterministic(string root)
	{
		string patches = Path.Combine(root, "ONI_Together", "Patches");
		foreach (string path in Directory.EnumerateFiles(patches, "*.cs", SearchOption.AllDirectories))
		{
			string source = File.ReadAllText(path);
			foreach (string body in MethodBodies(source))
			{
				bool hostSkip = body.Contains("!MultiplayerSession.IsTransportHost", StringComparison.Ordinal)
					|| body.Contains("MultiplayerSession.IsTransportHost) return false", StringComparison.Ordinal)
					|| body.Contains("MultiplayerSession.IsHost) return false", StringComparison.Ordinal);
				if (hostSkip && (body.Contains("Battery", StringComparison.Ordinal)
					|| body.Contains("Gas", StringComparison.Ordinal)
					|| body.Contains("Flatulence", StringComparison.Ordinal)
					|| body.Contains("Chore", StringComparison.Ordinal)))
					True(false, $"native deterministic simulation is skipped by transport role: {Relative(root, path)}");
			}
		}

		string immigrant = Read(root, "Patches/GamePatches/ImmigrantScreenPatch.cs");
		string optionsPacket = Path.Combine(root, "ONI_Together", "Networking", "Packets", "Social", "ImmigrantOptionsPacket.cs");
		True(!File.Exists(optionsPacket)
			&& !immigrant.Contains("ImmigrantOptionsRequestPacket", StringComparison.Ordinal)
			&& !immigrant.Contains("ImmigrantOptionsPacket", StringComparison.Ordinal)
			&& immigrant.Contains("DeterministicSimulation", StringComparison.Ordinal),
			"printing-pod options must be generated by native deterministic simulation on every peer, not host-relayed state");
		string selection = Read(root, "Networking/Packets/Social/ImmigrantSelectionPacket.cs");
		True(selection.Contains("IDeterministicGameCommand", StringComparison.Ordinal),
			"printing-pod selection must remain a deterministic command");
	}

	private static void EnsureImmigrationAdmissionBindsCurrentOffer(string root)
	{
		string selection = Read(root, "Networking/Packets/Social/ImmigrantSelectionPacket.cs");
		string offerState = Read(root, "Networking/Packets/Social/ImmigrantOfferState.cs");
		string dispatched = MethodBody(selection, "OnDispatched");
		string rejectAllFactory = MethodBody(selection, "CreateRejectAll");
		True(selection.Contains("public int OfferGeneration", StringComparison.Ordinal)
			&& selection.Contains("IsCurrentOfferAdmissionValid", StringComparison.Ordinal)
			&& selection.Contains("public string OfferCommitment", StringComparison.Ordinal)
			&& rejectAllFactory.Contains("PrintingPodNetId = printingPodNetId", StringComparison.Ordinal)
			&& rejectAllFactory.Contains("OfferGeneration = offerGeneration", StringComparison.Ordinal),
			"immigration selections and reject-all must carry an explicit telepad-bound offer generation and commitment");
		True(offerState.Contains("IsCurrentOfferAdmissionValid", StringComparison.Ordinal)
			&& offerState.Contains("_current.Commitment, packet.OfferCommitment", StringComparison.Ordinal)
			&& offerState.Contains("IsCurrentState()", StringComparison.Ordinal),
			"immigration admission must compare the current offer commitment and live telepad state, not merely a well-formed payload");
		True(AppearsBefore(dispatched, "ImmigrantOfferState.IsCurrentAdmissionValid(this)", "ApplyRejectAll")
			&& AppearsBefore(dispatched, "ImmigrantOfferState.IsCurrentAdmissionValid(this)", "DeliverSelectedOption"),
			"immigration must reject an unbound, stale, or not-currently-offered selection before reject-all or delivery side effects");
	}
}
