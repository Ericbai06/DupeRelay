using System;
using System.Collections.Generic;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.States;
using UnityEngine;

namespace ONI_Together.Networking.Determinism
{
	internal static partial class DeterministicSimulation
	{
			internal const int MaxCatchUpTicksPerFrame = 4;
			internal const int MaxHostLeadTicks = 6;
			internal const int MaxBufferedHostOpinionTicks = 64;
			internal const float ProtocolSimulationDeltaTime = 0.2f;

		private static readonly Dictionary<ulong, long> ClientAcknowledgedTicks = new();
		private static float _simulationDeltaTime;
		private static double _elapsedSimulationTime;
		private static double _hostTickAccumulator;
			private static bool _simulationTimeCommitted;
			private static long _baselineFlushGeneration;
			private static long _baselineFlushAppliedGeneration;
			private static Action<string> _baselineFlushFailureHandler;
			[ThreadStatic] private static bool _baselineFlushing;

		internal static float SimulationDeltaTime => _simulationDeltaTime;
		internal static float SimulationTime
			=> (float)(_elapsedSimulationTime
			           + (_simulating && !_simulationTimeCommitted
				           ? _simulationDeltaTime : 0f));
		internal static bool IsBaselineFlushing => _baselineFlushing;

			internal static bool RequestBaselineFlush(
				long generation, Action<string> failureHandler = null)
			{
				if (!MultiplayerSession.IsClient || generation <= 0
				    || !ReadyManager.IsCurrentClientSnapshot(generation))
					return false;
				if (_baselineFlushGeneration != generation)
				{
					_baselineFlushAppliedGeneration = 0;
					_baselineFlushFailureHandler = null;
				}
				_baselineFlushGeneration = generation;
				_baselineFlushFailureHandler = failureHandler;
				return true;
			}

		internal static bool TryBeginBaselineFlushFrame()
		{
			if (_baselineFlushing || _baselineFlushGeneration <= 0
			    || _baselineFlushAppliedGeneration ==
			    _baselineFlushGeneration
			    || Active || !HasBaseline(_baselineFlushGeneration)
			    || !ReadyManager.IsCurrentClientSnapshot(
				    _baselineFlushGeneration))
				return false;
			_interfaceRandomState = UnityEngine.Random.state;
			_interfaceKRandom = DeterministicKRandom.Current;
			DeterministicKRandom.SetCurrent(
				DeterministicKRandom.Restore(
					DeterministicKRandom.Capture(_simulationKRandom)));
			UnityEngine.Random.InitState(unchecked((int)(
				_random.StateHash ^ (ulong)Timeline.CurrentTick
				^ 0x424153454C494E45UL)));
			_baselineFlushing = true;
			return true;
		}

			internal static void EndBaselineFlushFrame()
			{
				if (!_baselineFlushing)
					return;
				try
				{
					DeterministicKRandom.SetCurrent(_interfaceKRandom);
					UnityEngine.Random.state = _interfaceRandomState;
				}
				finally
				{
					_baselineFlushAppliedGeneration =
						_baselineFlushGeneration;
					_baselineFlushing = false;
				}
			}

			internal static void CompleteBaselineFlush(long generation)
			{
				if (generation == _baselineFlushGeneration)
				{
					_baselineFlushGeneration = 0;
					_baselineFlushAppliedGeneration = 0;
					_baselineFlushFailureHandler = null;
				}
			}

			internal static void RejectBaselineFlush(Exception exception)
			{
				long generation = _baselineFlushGeneration;
				Action<string> failureHandler = _baselineFlushFailureHandler;
				CancelBaselineFlush();
				RejectBaseline(generation);
				if (generation <= 0
				    || !ReadyManager.IsCurrentClientSnapshot(generation))
					return;
				failureHandler?.Invoke(
					$"World baseline native flush failed: "
					+ $"{exception.GetType().Name}: {exception.Message}");
			}

			internal static void CancelBaselineFlush()
			{
				EndBaselineFlushFrame();
				_baselineFlushGeneration = 0;
				_baselineFlushAppliedGeneration = 0;
				_baselineFlushFailureHandler = null;
			}

		internal static int TicksToRunThisFrame(float unscaledDeltaTime)
		{
			if (_desynced)
				return 0;
			if (ControlsSimulation && !Active)
				return 0;
			if (!Active)
				return 1;
			bool isClient = MultiplayerSession.IsClient;
			DeterministicFramePlan plan = DeterministicTickScheduler.PlanFrame(
				CreateFrameInput(
					unscaledDeltaTime,
					_hostTickAccumulator,
					isClient));
			if (plan.ProcessControlCommand)
			{
				ProcessControlCommands();
				plan = DeterministicTickScheduler.PlanFrame(
					CreateFrameInput(unscaledDeltaTime, 0d, isClient));
			}
			_hostTickAccumulator = isClient
				? 0d
				: plan.RemainingAccumulator;
			return plan.GameplayTicks;
		}

		private static DeterministicFrameInput CreateFrameInput(
			float unscaledDeltaTime,
			double accumulator,
			bool isClient)
		{
			DeterministicFrameInput.PeerState peer = isClient
				? DeterministicFrameInput.PeerState.Client(
					Timeline.CurrentTick,
					Timeline.ConfirmedTick)
				: DeterministicFrameInput.PeerState.Host(CanHostAdvance());
			return new DeterministicFrameInput(
				new DeterministicFrameInput.FreezeState(
					_speedState == SpeedChangePacket.SpeedState.Paused,
					SpeedChangePacket.IsDeterministicBarrierPaused,
					Timeline.HasControlCommandsAtCurrentTick()),
				new DeterministicFrameInput.TimingState(
					_speedState,
					accumulator,
					unscaledDeltaTime),
				peer);
		}

		internal static void RegisterClientBaselineTick(ulong clientId, long tick)
		{
			if (clientId != 0 && tick >= 0)
				ClientAcknowledgedTicks[clientId] = tick;
		}

		internal static void ForgetClientTick(ulong clientId)
		{
			if (clientId != 0)
				ClientAcknowledgedTicks.Remove(clientId);
		}

		internal static bool AcceptClientTickAck(ulong clientId, long tick)
		{
			if (!MultiplayerSession.IsTransportHost || clientId == 0 || tick < 0
			    || tick > Timeline.CurrentTick
			    || !ClientAcknowledgedTicks.TryGetValue(clientId, out long previous)
			    || tick < previous)
				return false;
			ClientAcknowledgedTicks[clientId] = tick;
			return true;
		}

		internal static int CalculateClientCatchUpTicks(long currentTick, long confirmedTick)
		{
			if (currentTick < 0 || confirmedTick <= currentTick)
				return 0;
			long deficit = confirmedTick - currentTick;
			return (int)Math.Min(deficit, MaxCatchUpTicksPerFrame);
		}

		internal static bool IsHostLeadWithinWindow(long currentTick, long acknowledgedTick)
			=> currentTick >= 0 && acknowledgedTick >= 0
			   && currentTick - acknowledgedTick < MaxHostLeadTicks;

		private static bool CanHostAdvance()
		{
			foreach (MultiplayerPlayer player in MultiplayerSession.ConnectedPlayers.Values)
			{
				if (player.PlayerId == MultiplayerSession.HostUserID || !player.IsConnected
				    || !player.ProtocolVerified || player.readyState != ClientReadyState.Ready)
					continue;
				if (!ClientAcknowledgedTicks.TryGetValue(
					    player.PlayerId, out long acknowledged)
				    || !IsHostLeadWithinWindow(Timeline.CurrentTick, acknowledged))
					return false;
			}
			return true;
		}

		private static bool TrySetSimulationDeltaTime(float _)
		{
			if (MultiplayerSession.IsTransportHost)
			{
				_simulationDeltaTime = ProtocolSimulationDeltaTime;
				_simulationTimeCommitted = false;
				return true;
			}
			if (!HostOpinions.TryGetValue(
				    Timeline.CurrentTick, out DeterministicSyncOpinion opinion))
			{
				ReportLocalDesync(
					DeterministicDesyncReportKind.MissingHostOpinion,
					Timeline.CurrentTick,
					$"missing host delta time at tick {Timeline.CurrentTick}");
				return false;
			}
			_simulationDeltaTime = opinion.DeltaTime;
			_simulationTimeCommitted = false;
			return true;
		}

		private static void CommitSimulationTime()
		{
			if (_simulationTimeCommitted)
				return;
			_elapsedSimulationTime += _simulationDeltaTime;
			_simulationTimeCommitted = true;
		}

		private static void RestoreSimulationTime(double elapsed)
		{
			_elapsedSimulationTime = elapsed;
			_simulationTimeCommitted = true;
		}

		private static void ResetFlowControl()
		{
			ClientAcknowledgedTicks.Clear();
			_simulationDeltaTime = 0f;
			_elapsedSimulationTime = 0d;
			_hostTickAccumulator = 0d;
			_simulationTimeCommitted = true;
		}
	}
}
