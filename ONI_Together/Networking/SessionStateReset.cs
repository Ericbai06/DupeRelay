using ONI_Together.Misc.World;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Animation;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Tools.Build;
using ONI_Together.Networking.Packets.DLC;
using ONI_Together.Networking.Packets.DLC.Frosty;
using ONI_Together.Networking.Packets.DLC.SpacedOut;
using ONI_Together.Networking.Packets.DuplicantActions;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Patches.Bionics;
using ONI_Together.Patches.DLC.Bionic;
using ONI_Together.Patches.DLC.Common;
using ONI_Together.Patches.DLC.Cosmetics;
using ONI_Together.Patches.DLC.Frosty;
using ONI_Together.Patches.DLC.Prehistoric;
using ONI_Together.Patches.DLC.SpacedOut;
using ONI_Together.Patches.Duplicant;
using ONI_Together.Patches.GamePatches;
using ONI_Together.Networking.Determinism;
using ONI_Together.UI;

namespace ONI_Together.Networking
{
	public static class SessionStateReset
	{
		internal static bool ResetPresentationForBaseline(long hostTick, long generation)
		{
			if (!PresentationTickClock.ResetCorrectionForBaseline(hostTick, generation))
				return false;
			AnimSyncCoordinator.ResetSessionState();
			AnimSyncBatchPacket.ResetSessionState();
			DuplicantStateSender.ResetSessionState();
			DuplicantPresentationBatchPacket.ResetSessionState();
			CursorManager.ResetSessionState();
			PlayerCursorPacket.ResetSessionState();
			RemoteMotionPresenter.ResetSessionState();
			BuildingConfigPacket.ResetClientRevisionState();
			PlayAnimPacket.ClearState();
			NetworkingComponent.ResetPresentationFlushGate();
			return true;
		}

		public static void Reset()
		{
			ResetCore();
			ResetBionic();
			ResetSpacedOut();
			CosmeticsSyncGuard.ResetSessionState();
		}

			private static void ResetCore()
			{
				DeterministicSimulation.Reset();
				DeterministicVideoSequenceAdapter.ResetSessionState();
				ChatScreen.ResetSessionState();
			PresentationTickClock.ResetSessionState();
			NetworkingComponent.ResetPresentationFlushGate();
#if DEBUG
				ONI_Together.DebugTools.SoakTickBarrier.ResetSessionState();
#endif
				ReadyManager.ResetSessionState();
				WorldDataRequestPacket.ResetSessionState();
			PacketHandler.ResetSessionState();
			AnimSyncCoordinator.ResetSessionState();
			AnimSyncBatchPacket.ResetSessionState();
			DuplicantStateSender.ResetSessionState();
			DuplicantPresentationBatchPacket.ResetSessionState();
			CursorManager.ResetSessionState();
			PlayerCursorPacket.ResetSessionState();
			HostBroadcastPacket.ResetSessionState();
			ONI_Together.Networking.Transport.Lan.RiptideFrameCodec.ResetSessionState();
			PacketSender.ResetSessionState();
			ONI_Together.DebugTools.SyncStats.ResetNativeTransport();
			ProtocolRejectionBarrier.Reset();
			InstantiationBatcher.ResetSessionState();
			ColonyDiagnostic_Patches.ResetSessionState();
			SaveChunkAssembler.ResetSessionState();
			SaveFileTransferManager.ResetSessionState();
			TcpTransferStartPacket.CancelActiveDownload();
			SyncProgressPacket.ResetSessionState();
			BuildingConfigPacket.ResetSessionState();
			DuplicantChoreBroadcaster.ResetSessionState();
			StatusBroadcaster.ResetSessionState();
			RemoteMotionPresenter.ResetSessionState();
			DuplicantPriorityPacket.ResetSessionState();
			NetworkIdentity.ResetSessionState();
			AuthoritativeBuildExecutor.Reset();
			BuildCommitApplier.Reset();
			BuildLifecycleRegistry.Clear();
		}

		private static void ResetBionic()
		{
			BionicSyncGuard.ResetSessionState();
		}

		private static void ResetSpacedOut()
		{
			SpacedOutSyncGuard.ResetSessionState();
		}

	}
}
