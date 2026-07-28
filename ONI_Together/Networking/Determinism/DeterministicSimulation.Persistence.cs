using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;

namespace ONI_Together.Networking.Determinism
{
	internal static partial class DeterministicSimulation
	{
		internal static void StartHost(DeterministicBaseline baseline)
		{
			if (!baseline.IsValid)
				throw new System.ArgumentException(
					"Invalid persisted deterministic baseline", nameof(baseline));
			if (!DeterministicEntityRegistry.ApplyManifest(baseline.EntityManifest))
				throw new System.InvalidOperationException(
					"Persisted deterministic entity manifest does not match the loaded world");
			Timeline.Restore(
				baseline.Tick, baseline.CommandSequence, baseline.PendingCommands);
			_random = new DeterministicRandom(1);
			_random.Restore(baseline.RandomState, baseline.Tick);
			_simulationKRandom = DeterministicKRandom.Restore(baseline.KRandomState);
			NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
				baseline.NextNetId, baseline.NextLifecycleRevision);
			if (!ImmigrantOfferState.Restore(baseline.ImmigrantOffer))
				throw new System.InvalidOperationException(
					"Persisted deterministic immigrant offer is invalid");
			HostOpinions.Clear();
			ResetDesyncReports();
			_lastRandomHash = _random.StateHash;
			_pendingBaselineGeneration = 0;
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
			if (!ReconcileEntitySimulation())
				throw new System.InvalidOperationException(
					"Deterministic entity simulation invariant failed");
		}
	}
}
