using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;
using Shared.Interfaces.Networking;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ONI_Together.Networking.Determinism
{
	internal static partial class DeterministicSimulation
	{
		private static readonly DeterministicCommandTimeline Timeline = new();
		private static readonly Dictionary<long, DeterministicSyncOpinion> HostOpinions = new();
		private static DeterministicRandom _random;
		private static Random.State _interfaceRandomState;
		private static KRandom _simulationKRandom;
		private static KRandom _interfaceKRandom;
		private static bool _simulating;
		private static ulong _lastRandomHash;
		private static long _pendingBaselineGeneration;
		private static long _activeBaselineGeneration;
		private static bool _desynced;
		private static string _desyncReason = string.Empty;
		private const int StateOpinionIntervalTicks = 30;

			internal static bool Active
			=> _random != null
			   && MultiplayerSession.InSession
			   && (MultiplayerSession.IsTransportHost
				   || _activeBaselineGeneration == _pendingBaselineGeneration
			       && _activeBaselineGeneration > 0);
		internal static bool IsSimulating => _simulating;
		internal static bool ControlsSimulation
			=> MultiplayerSession.InSession;
		internal static bool IsDesynced => _desynced;
		internal static string DesyncReason => _desyncReason;
		internal static long CurrentTick => Timeline.CurrentTick;

		internal static int NextIndependentSeed(ulong domain)
		{
			if (_baselineFlushing && _random != null)
				return unchecked((int)(_random.StateHash ^ domain));
			if (!_simulating || _random == null)
				return Environment.TickCount;
			return _random.NextSeed(domain);
		}

		internal static KRandom CurrentKRandom()
			=> _simulating || _baselineFlushing
				? DeterministicKRandom.Current
				: new KRandom();

		internal static int NextLegacyRandomSeed()
			=> _baselineFlushing && _random != null
				? unchecked((int)(_random.StateHash ^ (ulong)Timeline.CurrentTick))
				: _simulating
				? DeterministicKRandom.Current.Next()
				: Environment.TickCount;

		internal static bool SuppressDuplicateCommandOutput(IPacket packet)
			=> DeterministicCommandContext.IsApplying
			   && packet is not DeterministicBaselinePacket
			   && packet is not DeterministicCommandPacket
			   && packet is not DeterministicTickPacket;

		internal static bool IsGameplayCommand(IPacket packet)
			=> packet is IDeterministicGameCommand
			   && packet is not (PlayerCursorPacket
				   or ChatMessagePacket
				   or TrailPointsPacket
				   or TrailDeletePacket
				   or PingPacket);

		internal static void StartHost(ulong seed, long tick)
		{
			if (seed == 0 || tick < 0)
				throw new ArgumentOutOfRangeException(nameof(seed));
			Timeline.Restore(tick, 0);
			_random = new DeterministicRandom(seed);
			_random.Restore(_random.State, tick);
			_simulationKRandom = new KRandom(unchecked((int)(seed ^ seed >> 32)));
			HostOpinions.Clear();
			_lastRandomHash = _random.StateHash;
			_pendingBaselineGeneration = 0;
			_activeBaselineGeneration = 0;
			_desynced = false;
			_desyncReason = string.Empty;
			ResetFlowControl();
			DeterministicGameplayCoroutineScheduler.Reset();
			RestoreSimulationTime(Time.time);
			if (!ReconcileEntitySimulation())
				throw new InvalidOperationException(
					"Deterministic entity simulation invariant failed");
		}

		internal static DeterministicBaseline CaptureBaseline()
		{
			if (_random == null)
				throw new InvalidOperationException("Deterministic simulation is not initialized");
			DeterministicBaselineReadiness.RequireQuiescent(
				"capture a deterministic baseline");
			(int nextNetId, ulong nextAuthorityRevision) =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			return new DeterministicBaseline(
				Timeline.CurrentTick,
				_elapsedSimulationTime,
				Timeline.LastExecutedSequence,
				_random.State,
				DeterministicKRandom.Capture(_simulationKRandom),
				nextNetId,
				nextAuthorityRevision,
				Timeline.CapturePending(),
				DeterministicGamePhaseState.Capture(),
				DeterministicWorldDamageScheduler.Capture(),
				DeterministicWorldDamageScheduler.CaptureSuppression());
		}

		internal static bool ApplyBaseline(
			long generation,
			DeterministicBaseline baseline)
		{
			if (generation <= 0 || generation <= _pendingBaselineGeneration || !baseline.IsValid)
				return false;
			Timeline.Restore(
				baseline.Tick,
				baseline.CommandSequence,
				baseline.PendingCommands);
			_random ??= new DeterministicRandom(1);
			_random.Restore(baseline.RandomState, baseline.Tick);
			_simulationKRandom = DeterministicKRandom.Restore(baseline.KRandomState);
			NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
				baseline.NextNetId, baseline.NextAuthorityRevision);
			HostOpinions.Clear();
			_lastRandomHash = _random.StateHash;
			_pendingBaselineGeneration = generation;
			_activeBaselineGeneration = 0;
			_desynced = false;
			_desyncReason = string.Empty;
			ResetFlowControl();
			RestoreSimulationTime(baseline.ElapsedSimulationTime);
			DeterministicGamePhaseState.Restore(baseline.GamePhase);
			DeterministicWorldDamageScheduler.Restore(baseline.WorldDamageTasks);
			DeterministicWorldDamageScheduler.RestoreSuppression(
				baseline.WorldDamageSuppression);
			DeterministicGameplayCoroutineScheduler.Reset();
			return true;
		}

		internal static bool HasBaseline(long generation)
			=> generation > 0 && generation == _pendingBaselineGeneration;

		internal static bool CommitBaseline(long generation)
		{
			if (!HasBaseline(generation))
				return false;
			if (!ReconcileEntitySimulation())
				return false;
			_activeBaselineGeneration = generation;
			return true;
		}

		private static bool ReconcileEntitySimulation()
		{
			return ONI_Together.Scripts.Creatures.CreatureMultiplayerInitializer.ReconcileAll()
			       && ONI_Together.Scripts.Duplicants.MinionMultiplayerInitializer.ReconcileAll();
		}

		internal static void RejectBaseline(long generation)
		{
			if (generation <= 0 || generation != _pendingBaselineGeneration)
				return;
			Reset();
		}

		internal static bool ScheduleClientCommand(IPacket packet, DispatchContext context)
		{
			if (_desynced || !Active || !MultiplayerSession.IsTransportHost || !IsGameplayCommand(packet)
			    || context.SenderIsHost
			    || packet is DeterministicGameplayEventPacket gameplayEvent
			    && !gameplayEvent.AllowsClientSubmission
			    || MultiplayerSession.GetPlayer(context.SenderId)?.ProtocolVerified != true)
				return false;
			return ScheduleCommand(packet, context.SenderId);
		}

		internal static bool ScheduleHostCommand(IPacket packet)
		{
			if (_desynced || !Active || !MultiplayerSession.IsTransportHost || !IsGameplayCommand(packet)
			    || !MultiplayerSession.HostUserID.IsValid())
				return false;
			return ScheduleCommand(packet, MultiplayerSession.HostUserID);
		}

		private static bool ScheduleCommand(
			IPacket packet,
			ulong senderId)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				packet.Serialize(writer);
			DeterministicCommand command = Timeline.ScheduleHost(
				senderId,
				PacketRegistry.GetPacketId(packet),
				stream.ToArray());
			PacketSender.SendToAllClients(
				new DeterministicCommandPacket(command),
				PacketSendMode.ReliableImmediate);
			return true;
		}

		internal static CommandAdmissionResult AcceptCommand(DeterministicCommand command)
		{
			if (_desynced)
				return CommandAdmissionResult.Invalid;
			CommandAdmissionResult result = Timeline.TryEnqueue(command);
			if (result is not (CommandAdmissionResult.Accepted or CommandAdmissionResult.Duplicate))
				PauseForDesync($"command admission {result} at tick {command.Tick}");
			else
				ConfirmReadyOpinions();
			return result;
		}

		internal static void ObserveHostOpinion(DeterministicSyncOpinion opinion)
		{
			if (_desynced)
				return;
			if (!Active || !MultiplayerSession.IsClient || opinion.Tick <= Timeline.CurrentTick)
			{
				PauseForDesync($"invalid host opinion at tick {opinion.Tick}");
				return;
			}
			if (opinion.Tick > Timeline.CurrentTick + MaxBufferedHostOpinionTicks)
			{
				PauseForDesync($"host opinion exceeded receive window at tick {opinion.Tick}");
				return;
			}
			HostOpinions[opinion.Tick] = opinion;
			ConfirmReadyOpinions();
		}

		internal static bool BeforeSimulationTick(float localDeltaTime)
		{
			if (_desynced)
				return false;
			if (!Active)
				return true;
			long before = Timeline.CurrentTick;
			if (MultiplayerSession.IsHost)
			{
				if (!CanHostAdvance())
					return false;
				Timeline.ConfirmThrough(before + 1);
			}
			IReadOnlyList<DeterministicCommand> commands = Timeline.AdvanceOneTick();
			if (Timeline.CurrentTick == before)
				return false;
			if (!TrySetSimulationDeltaTime(localDeltaTime))
				return false;

			_interfaceRandomState = Random.state;
			_interfaceKRandom = DeterministicKRandom.Current;
			DeterministicKRandom.SetCurrent(_simulationKRandom);
			Random.InitState(_random.BeginSimulationTick(Timeline.CurrentTick));
			_simulating = true;
			DeterministicFrameManagers.RunBeforeSimulation();
			foreach (DeterministicCommand command in commands)
				DispatchCommand(command);
			return true;
		}

		internal static void AfterSimulationTick()
		{
			if (!Active || !_simulating)
				return;
			DeterministicFrameManagers.RunAfterSimulation();
			CommitSimulationTime();
			var opinion = new DeterministicSyncOpinion(
					Timeline.CurrentTick,
					Timeline.LastExecutedSequence,
					CombineHash(
					CombineHash(_random.StateHash, Random.state),
						CombineAllocatorHash(
							CombineHash(
									DeterministicKRandom.Hash(
										DeterministicKRandom.Capture(DeterministicKRandom.Current)),
									CombineHash(
										DeterministicWorldDamageScheduler.StateHash(),
										DeterministicGameplayCoroutineScheduler.StateHash())))),
					_simulationDeltaTime,
					Timeline.CurrentTick % StateOpinionIntervalTicks == 0
					? ProductionStateHash.CaptureCurrent()
					: null);
			_lastRandomHash = opinion.RandomStateHash;
			EndRandomScope(throwOnFailure: true);
			DeterministicSaveCoordinator.RunReady();
			Networking.Packets.World.WorldDataRequestPacket.SendDeferredReady();
			if (MultiplayerSession.IsHost)
			{
				PacketSender.SendToAllClients(new DeterministicTickPacket
				{
					Tick = opinion.Tick,
						CommandSequence = opinion.CommandSequence,
						RandomStateHash = opinion.RandomStateHash,
						DeltaTime = opinion.DeltaTime,
						StateHashes = opinion.StateHashes,
				}, PacketSendMode.ReliableImmediate);
				return;
			}
			if (!HostOpinions.Remove(opinion.Tick, out DeterministicSyncOpinion expected))
			{
				PauseForDesync($"missing host opinion at tick {opinion.Tick}");
				return;
			}
			if (!expected.Matches(opinion))
			{
				ProductionDesyncDomain domains =
					expected.StateHashes?.DifferentDomains(opinion.StateHashes)
					?? ProductionDesyncDomain.None;
					PauseForDesync(
						$"RNG, command, or entity state mismatch at tick {opinion.Tick}; domains={domains}");
				}
				if (!_desynced)
					PacketSender.SendToHost(
						new DeterministicTickAckPacket { Tick = opinion.Tick },
						PacketSendMode.ReliableImmediate);
		}

		internal static void AbortSimulationTick(Exception exception)
		{
			if (!_simulating)
				return;
			EndRandomScope(throwOnFailure: false);
			PauseForDesync($"simulation exception at tick {Timeline.CurrentTick}: {exception}");
		}

		internal static void AcceptRemoteDesync(
			ulong reporterId, long tick, string reason)
		{
			if (!MultiplayerSession.IsTransportHost || reporterId == 0)
				return;
			PauseForDesync(
				$"client {reporterId} reported tick {tick}: {reason}",
				reportToHost: false);
			PacketSender.SendToAllClients(new DeterministicSessionDesyncPacket
			{
				Tick = tick,
				ReporterId = reporterId,
				Reason = reason
			}, PacketSendMode.ReliableImmediate);
		}

		internal static void AcceptSessionDesync(
			ulong reporterId, long tick, string reason)
			=> PauseForDesync(
				$"session stopped by {reporterId} at tick {tick}: {reason}",
				reportToHost: false);

		internal static void Reset()
		{
			CancelBaselineFlush();
			if (_simulating)
				Random.state = _interfaceRandomState;
			_simulating = false;
			_random = null;
			_simulationKRandom = null;
			_interfaceKRandom = null;
			_lastRandomHash = 0;
			_pendingBaselineGeneration = 0;
			_activeBaselineGeneration = 0;
			_desynced = false;
			_desyncReason = string.Empty;
			Timeline.Reset();
			HostOpinions.Clear();
			DeterministicFrameManagers.Reset();
			ResetFlowControl();
		}

		private static void DispatchCommand(DeterministicCommand command)
		{
			IPacket packet = PacketRegistry.Create(command.PacketId);
			using var stream = new MemoryStream(command.Payload);
			using var reader = new BinaryReader(stream);
			packet.Deserialize(reader);
			if (reader.BaseStream.Position != reader.BaseStream.Length)
				throw new InvalidDataException("Deterministic command contains trailing bytes");
			MultiplayerPlayer player = MultiplayerSession.GetPlayer(command.SenderId);
			long generation = player?.ConnectionGeneration ?? 0;
			var context = new DispatchContext(
				command.SenderId,
				command.SenderId == MultiplayerSession.HostUserID,
				generation,
				PacketHandler.ClientSessionEpoch);
			context = context.AsVerifiedHostBroadcast();
			using var commandScope = DeterministicCommandContext.Enter(command.SenderId);
			if (!PacketHandler.DispatchNested(packet, context))
				throw new InvalidOperationException(
					$"Deterministic command {command.Sequence} was rejected by {packet.GetType().Name}");
		}

		private static void EndRandomScope(bool throwOnFailure)
		{
			Exception failure = null;
			try
			{
				_simulationKRandom = DeterministicKRandom.Current;
				DeterministicKRandom.SetCurrent(_interfaceKRandom);
				Random.state = _interfaceRandomState;
			}
			catch (Exception exception)
			{
				DebugConsole.LogError(
					$"[DeterministicSync] Failed to restore interface RNG: {exception}",
					false);
				failure = exception;
			}
			finally
			{
				_simulating = false;
			}
			if (throwOnFailure && failure != null)
				throw new InvalidOperationException(
					"Failed to restore interface RNG state", failure);
		}

		private static ulong CombineHash(ulong stateHash, Random.State unityState)
		{
			ulong hash = stateHash;
			int size = Marshal.SizeOf<Random.State>();
			IntPtr buffer = Marshal.AllocHGlobal(size);
			try
			{
				Marshal.StructureToPtr(unityState, buffer, false);
				var bytes = new byte[size];
				Marshal.Copy(buffer, bytes, 0, size);
				foreach (byte value in bytes)
					hash = (hash ^ value) * 1099511628211UL;
			}
			finally
			{
				Marshal.FreeHGlobal(buffer);
			}
			return hash == 0 ? 1UL : hash;
		}

		private static ulong CombineHash(ulong left, ulong right)
			=> ((left ^ right) * 1099511628211UL) is 0 ? 1UL
				: (left ^ right) * 1099511628211UL;

		private static ulong CombineAllocatorHash(ulong hash)
		{
			(int nextNetId, ulong nextAuthorityRevision) =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			hash = CombineHash(hash, unchecked((uint)nextNetId));
			return CombineHash(hash, nextAuthorityRevision);
		}

		private static void PauseForDesync(
			string reason, bool reportToHost = true)
		{
			if (_desynced)
				return;
			_desynced = true;
			_desyncReason = reason ?? string.Empty;
			DebugConsole.LogError($"[DeterministicSync] Desync: {reason}", false);
			if (reportToHost && MultiplayerSession.IsClient)
				PacketSender.SendToHost(new DeterministicDesyncReportPacket
				{
					Tick = Timeline.CurrentTick,
					Reason = _desyncReason.Length <= 1024
						? _desyncReason
						: _desyncReason.Substring(0, 1024)
				}, PacketSendMode.ReliableImmediate);
			SpeedControlScreen speed = SpeedControlScreen.Instance;
			if (speed != null && !speed.IsPaused)
				speed.Pause(false);
		}

		private static void ConfirmReadyOpinions()
		{
			long next = Timeline.ConfirmedTick + 1;
			while (HostOpinions.TryGetValue(next, out DeterministicSyncOpinion opinion)
			       && Timeline.LastSequence >= opinion.CommandSequence)
			{
				if (!Timeline.ConfirmThrough(next))
				break;
				next++;
			}
		}
	}
}
