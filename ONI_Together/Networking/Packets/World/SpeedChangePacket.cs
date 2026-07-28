using System;
using System.IO;
using System.Threading;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.States;
using ONI_Together.Patches;
using Shared.Interfaces.Networking;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.World
{
	public class SpeedChangePacket : IPacket, IClientRelayable, IDeterministicGameCommand
	{
		public enum SpeedState : int
		{
			Paused = -1,
			Normal = 0,
			Double = 1,
			Triple = 2
		}

		internal enum BarrierTransition : byte
		{
			None,
			Pause,
			Restore,
		}

		private static int _deterministicBarrierLocked;

		public SpeedState Speed { get; private set; }
		internal BarrierTransition Transition { get; private set; }
		internal static bool IsBarrierPauseLocked => MultiplayerSession.IsTransportHost
			? ReadyManager.HasActiveSyncBarrier
			  || Volatile.Read(ref _deterministicBarrierLocked) != 0
			: GameClient.State == ClientState.LoadingWorld
			  || Volatile.Read(ref _deterministicBarrierLocked) != 0;
		internal static bool IsDeterministicBarrierPaused
			=> Volatile.Read(ref _deterministicBarrierLocked) != 0;

		public SpeedChangePacket() { }

		public SpeedChangePacket(SpeedState speed)
		{
			Speed = speed;
		}

		internal SpeedChangePacket(
			SpeedState speed, BarrierTransition transition)
		{
			Speed = speed;
			Transition = transition;
		}

		public static void ResetSessionState()
			=> Interlocked.Exchange(ref _deterministicBarrierLocked, 0);

		public static void SubmitLocalChange(SpeedState speed)
		{
			if (!MultiplayerSession.InSession || !IsValidSpeed(speed))
				return;

			if (MultiplayerSession.IsTransportHost)
			{
				if (!CanApplyDuringSyncBarrier(ReadyManager.HasActiveSyncBarrier, speed))
					speed = SpeedState.Paused;
				Determinism.DeterministicSimulation.ScheduleHostCommand(
					new SpeedChangePacket(speed));
			}
			else
				PacketSender.SendToHost(
					new SpeedChangePacket(speed), PacketSendMode.ReliableImmediate);
		}

		internal static void EnforceClientWorldLoadPause()
		{
			if (GameClient.State != ClientState.LoadingWorld)
				return;
			Interlocked.Exchange(ref _deterministicBarrierLocked, 1);
			new SpeedChangePacket(SpeedState.Paused).ApplySpeed();
		}

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			writer.Write((int)Speed);
			writer.Write((byte)Transition);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			SpeedState speed = (SpeedState)reader.ReadInt32();
			if (!IsValidSpeed(speed))
				throw new InvalidDataException("Invalid speed command");
			Speed = speed;
			Transition = (BarrierTransition)reader.ReadByte();
			if (Transition is < BarrierTransition.None
			    or > BarrierTransition.Restore)
				throw new InvalidDataException("Invalid barrier speed transition");
			if (Transition == BarrierTransition.Pause
			    && Speed != SpeedState.Paused)
				throw new InvalidDataException("Barrier speed command must pause");
			if (Transition == BarrierTransition.Restore
			    && Speed == SpeedState.Paused)
				throw new InvalidDataException("Barrier restore command must resume");
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();
			DispatchContext context = PacketHandler.CurrentContext;
			TryExecuteDeterministicTransition(
				context.IsDeterministicCommand, ApplySpeed);
		}

		internal bool TryExecuteDeterministicTransition(
			bool isDeterministicCommand, Func<bool> applySpeed)
		{
			if (!isDeterministicCommand)
				return false;
			if (applySpeed == null)
				throw new ArgumentNullException(nameof(applySpeed));
			if (Transition == BarrierTransition.None
			    && Volatile.Read(ref _deterministicBarrierLocked) != 0)
				return false;
			if (!applySpeed())
				return false;
			if (Transition == BarrierTransition.Pause)
			{
				Interlocked.Exchange(ref _deterministicBarrierLocked, 1);
				if (MultiplayerSession.IsTransportHost)
				{
					if (Determinism.DeterministicSimulation.IsSimulating)
						Determinism.DeterministicSimulation
							.MarkBarrierPauseAwaitingTickCompletion();
					else
						ReadyManager.RecordBarrierPauseApplied();
				}
			}
			else if (Transition == BarrierTransition.Restore)
				Interlocked.Exchange(ref _deterministicBarrierLocked, 0);
			return true;
		}

		internal static bool CanApplyDuringSyncBarrier(bool barrierActive, SpeedState requested)
			=> !barrierActive || requested == SpeedState.Paused;

		internal bool IsValidDeterministicAdmission(
			bool controlOnly,
			bool frozen,
			bool barrierPaused)
		{
			if (controlOnly)
				return frozen
				       && Speed != SpeedState.Paused
				       && Transition == (barrierPaused
					       ? BarrierTransition.Restore
					       : BarrierTransition.None);
			if (Transition == BarrierTransition.Restore)
				return false;
			return !frozen || Speed == SpeedState.Paused;
		}

		internal static bool ShouldBlockLocalSpeedControl(
			bool inSession,
			bool isSyncing,
			bool barrierPauseLocked)
			=> inSession && !isSyncing && barrierPauseLocked;

		private bool ApplySpeed()
		{
			if (SpeedControlScreen.Instance == null)
				return false;
			SpeedControlScreen_SendSpeedPacketPatch.IsSyncing = true;
			try
			{
				if (Speed == SpeedState.Paused)
				{
					if (!SpeedControlScreen.Instance.IsPaused)
						SpeedControlScreen.Instance.TogglePause();
				}
				else
				{
					if (SpeedControlScreen.Instance.IsPaused)
						SpeedControlScreen.Instance.TogglePause();
					SpeedControlScreen.Instance.SetSpeed((int)Speed);
				}
			}
			finally
			{
				SpeedControlScreen_SendSpeedPacketPatch.IsSyncing = false;
			}
			Determinism.DeterministicSimulation.SetSpeedState(Speed);
			return true;
		}

		private static bool IsValidSpeed(SpeedState speed)
			=> speed is SpeedState.Paused or SpeedState.Normal or SpeedState.Double or SpeedState.Triple;
	}
}
