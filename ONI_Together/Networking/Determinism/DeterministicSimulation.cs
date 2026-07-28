using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.World;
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
		private static SpeedChangePacket.SpeedState _speedState =
			SpeedChangePacket.SpeedState.Normal;
		private static bool _barrierPauseAwaitingTickCompletion;
		private static bool _pauseCommandPending;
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
		internal static bool IsGameplayPaused
			=> _speedState == SpeedChangePacket.SpeedState.Paused
			   || SpeedChangePacket.IsDeterministicBarrierPaused;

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
			=> packet is IDeterministicGameCommand;

		internal static void StartHost(ulong seed, long tick)
		{
			if (seed == 0 || tick < 0)
				throw new ArgumentOutOfRangeException(nameof(seed));
			Timeline.Restore(tick, 0);
			_random = new DeterministicRandom(seed);
			_random.Restore(_random.State, tick);
			_simulationKRandom = new KRandom(unchecked((int)(seed ^ seed >> 32)));
			HostOpinions.Clear();
			ResetDesyncReports();
			_lastRandomHash = _random.StateHash;
			_pendingBaselineGeneration = 0;
			_activeBaselineGeneration = 0;
			_desynced = false;
			_desyncReason = string.Empty;
			_speedState = SpeedControlScreen.Instance == null
				? SpeedChangePacket.SpeedState.Normal
				: SpeedControlScreen.Instance.IsPaused
					? SpeedChangePacket.SpeedState.Paused
					: (SpeedChangePacket.SpeedState)
					SpeedControlScreen.Instance.GetSpeed();
			_pauseCommandPending = false;
			ResetFlowControl();
			DeterministicGameplayCoroutineScheduler.Reset();
			RestoreSimulationTime(tick * (double)ProtocolSimulationDeltaTime);
			if (!DeterministicEntityRegistry.ReconcileAll()
			    || !ReconcileEntitySimulation())
				throw new InvalidOperationException(
					"Deterministic entity simulation invariant failed");
		}

		internal static DeterministicBaseline CaptureBaseline()
		{
			if (_random == null)
				throw new InvalidOperationException("Deterministic simulation is not initialized");
			DeterministicBaselineReadiness.RequireQuiescent(
				"capture a deterministic baseline");
			IReadOnlyList<DeterministicEntityManifestEntry> entityManifest =
				DeterministicEntityRegistry.CaptureManifest();
			(int nextNetId, ulong nextLifecycleRevision) =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			return new DeterministicBaseline(
				new DeterministicBaseline.ClockState(
					Timeline.CurrentTick,
					_elapsedSimulationTime,
					Timeline.LastExecutedSequence),
				new DeterministicBaseline.RandomStates(
					_random.State,
					DeterministicKRandom.Capture(_simulationKRandom),
					DeterministicImmigrantDecks.Capture()),
				new DeterministicBaseline.WorldState(
					new DeterministicBaseline.AllocatorState(
						nextNetId, nextLifecycleRevision, entityManifest),
					new DeterministicBaseline.PendingState(
						Timeline.CapturePending(),
						DeterministicGamePhaseState.Capture(),
						ImmigrantOfferState.Capture()),
					new DeterministicBaseline.WorldDamageState(
						DeterministicWorldDamageScheduler.Capture(),
						DeterministicWorldDamageScheduler.CaptureSuppression())));
		}

		internal static bool ApplyBaseline(
			long generation,
			DeterministicBaseline baseline)
		{
			if (generation <= 0 || generation <= _pendingBaselineGeneration || !baseline.IsValid)
				return false;
			if (!DeterministicEntityRegistry.ApplyManifest(baseline.EntityManifest))
				return false;
			Timeline.Restore(
				baseline.Tick,
				baseline.CommandSequence,
				baseline.PendingCommands);
			_pauseCommandPending = HasPendingPauseCommand(
				baseline.PendingCommands);
			_random ??= new DeterministicRandom(1);
			_random.Restore(baseline.RandomState, baseline.Tick);
			_simulationKRandom = DeterministicKRandom.Restore(baseline.KRandomState);
			DeterministicImmigrantDecks.Restore(baseline.ImmigrantDecks);
			NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
				baseline.NextNetId, baseline.NextLifecycleRevision);
			if (!ImmigrantOfferState.Restore(baseline.ImmigrantOffer))
				return false;
			HostOpinions.Clear();
			ResetDesyncReports();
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
			return DeterministicEntityRegistry.ValidateAll()
			       && ONI_Together.Scripts.Creatures.CreatureMultiplayerInitializer.ReconcileAll()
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
			    || packet is SpeedChangePacket speedChange
			    && (speedChange.Transition !=
			        SpeedChangePacket.BarrierTransition.None
			        || !SpeedChangePacket.CanApplyDuringSyncBarrier(
				        ReadyManager.HasActiveSyncBarrier, speedChange.Speed))
			    || MultiplayerSession.GetPlayer(context.SenderId)?.ProtocolVerified != true)
				return false;
			if (_pauseCommandPending
			    || IsGameplayPaused
			    && packet is not SpeedChangePacket
			    {
				    Speed: not SpeedChangePacket.SpeedState.Paused
			    })
				return false;
			return ScheduleCommand(
				packet,
				context.SenderId,
				IsPausedResumeControl(packet));
		}

		internal static CommandAdmissionResult AcceptCommand(DeterministicCommand command)
		{
			if (_desynced)
				return CommandAdmissionResult.Invalid;
			if (!IsValidCommandAdmission(command))
				return CommandAdmissionResult.Invalid;
			CommandAdmissionResult result = Timeline.TryEnqueue(command);
			if (result is not (CommandAdmissionResult.Accepted or CommandAdmissionResult.Duplicate))
				ReportLocalDesync(
					DeterministicDesyncReportKind.CommandAdmission,
					command.Tick,
					$"command admission {result} at tick {command.Tick}");
			else
			{
				if (IsPauseCommand(command))
					_pauseCommandPending = true;
				ConfirmReadyOpinions();
			}
			return result;
		}

		internal static void ObserveHostOpinion(DeterministicSyncOpinion opinion)
		{
			if (_desynced)
				return;
			if (!Active || !MultiplayerSession.IsClient || opinion.Tick <= Timeline.CurrentTick)
			{
				ReportLocalDesync(
					DeterministicDesyncReportKind.InvalidHostOpinion,
					opinion.Tick,
					$"invalid host opinion at tick {opinion.Tick}");
				return;
			}
			if (opinion.Tick > Timeline.CurrentTick + MaxBufferedHostOpinionTicks)
			{
				ReportLocalDesync(
					DeterministicDesyncReportKind.InvalidHostOpinion,
					opinion.Tick,
					$"host opinion exceeded receive window at tick {opinion.Tick}");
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
			if (IsGameplayPaused)
				return false;
			long before = Timeline.CurrentTick;
			if (MultiplayerSession.IsTransportHost)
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
			DeterministicSyncOpinion opinion = CreateSyncOpinion();
			_lastRandomHash = opinion.RandomStateHash;
			EndRandomScope(throwOnFailure: true);
			if (_barrierPauseAwaitingTickCompletion)
			{
				_barrierPauseAwaitingTickCompletion = false;
				ReadyManager.RecordBarrierPauseApplied();
			}
			DeterministicSaveCoordinator.RunReady();
			Networking.Packets.World.WorldDataRequestPacket.SendDeferredReady();
			if (MultiplayerSession.IsTransportHost)
			{
				PublishHostOpinion(opinion);
				return;
			}
			VerifyClientOpinion(opinion);
		}

		private static DeterministicSyncOpinion CreateSyncOpinion()
			=> new(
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

		private static void VerifyClientOpinion(DeterministicSyncOpinion opinion)
		{
			if (!HostOpinions.Remove(opinion.Tick, out DeterministicSyncOpinion expected))
			{
				ReportLocalDesync(
					DeterministicDesyncReportKind.MissingHostOpinion,
					opinion.Tick,
					$"missing host opinion at tick {opinion.Tick}",
					actual: opinion);
				return;
			}
			if (!expected.Matches(opinion))
			{
				ProductionDesyncDomain domains =
					expected.StateHashes?.DifferentDomains(opinion.StateHashes)
					?? ProductionDesyncDomain.None;
				ReportLocalDesync(
					DeterministicDesyncReportKind.StateMismatch,
					opinion.Tick,
					$"RNG, command, or entity state mismatch at tick {opinion.Tick}; domains={domains}",
					expected, opinion);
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
			ReportLocalDesync(
				DeterministicDesyncReportKind.SimulationException,
				Timeline.CurrentTick,
				$"simulation exception at tick {Timeline.CurrentTick}: {exception}");
		}

		internal static void AcceptSessionDesync(
			ulong reporterId, long tick, string reason)
			=> EscalateSessionDesync(
				reporterId,
				tick,
				$"session stopped by {reporterId} at tick {tick}: {reason}");

		internal static void Reset()
		{
			CancelBaselineFlush();
			DeterministicBaselinePacket.ResetDeferred();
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
			_speedState = SpeedChangePacket.SpeedState.Normal;
			_barrierPauseAwaitingTickCompletion = false;
			_pauseCommandPending = false;
			Timeline.Reset();
			HostOpinions.Clear();
			ResetDesyncReports();
			DeterministicFrameManagers.Reset();
			ResetFlowControl();
			ImmigrantOfferState.ResetSessionState();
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
			(int nextNetId, ulong nextLifecycleRevision) =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			hash = CombineHash(hash, unchecked((uint)nextNetId));
			return CombineHash(hash, nextLifecycleRevision);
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
