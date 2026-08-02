using System;
using System.Linq;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class Protocol12DeterministicFixture
	{
		internal static void UseSyntheticRuntime()
		{
			DeterministicSimulation
				.SetNativeLifecycleValidationProviderForTests(
					static (
						string operation,
						out string diagnostic) =>
					{
						diagnostic =
							$"syntheticNativeLifecycle=true;"
							+ $"operation={operation}";
						return true;
					});
			DeterministicSimulation
				.SetEntitySimulationReconcileProviderForTests(
					static (
						string operation,
						out string diagnostic) =>
					{
						diagnostic =
							$"syntheticEntityReconciliation=true;"
							+ $"operation={operation}";
						return true;
					});
			DeterministicSimBucketPhase.SetRegistrationCursorProviderForTests(
				static () => true);
			DeterministicSimBucketPhase
				.SetRegistrationCommitmentProviderForTests(
					CreateRegistrationCommitment);
			DeterministicEntityRegistry.SetLiveRootsForTests(
				static () => Array.Empty<SaveLoadRoot>());
			DeterministicEntityRegistry.SetReconstructedElementsForTests(
				static () => Array.Empty<Element>());
			DeterministicConversationState.SetManagersForTests(
				static () => Array.Empty<ConversationManager>());
		}

		internal static DeterministicRegistrationCommitment
			CreateRegistrationCommitment()
			=> CreateRegistrationCommitment(
				"synthetic:root|.|state-machine|Fixture");

		internal static DeterministicRegistrationCommitment
			CreateRegistrationCommitment(string stableKey)
		{
			if (!DeterministicRegistrationCommitment.TryCreate(
				    new[]
				    {
						    new DeterministicRegistrationDescriptor(
							    "state",
							    stableKey,
						    "Synthetic.StateBucket",
						    "Fixture SIM_1000ms",
						    0),
				    },
				    out DeterministicRegistrationCommitment commitment))
				throw new InvalidOperationException(
					"Could not create the synthetic registration commitment");
			return commitment;
		}

		internal static DeterministicBaseline CreateBaseline(
			long tick = 0,
			double elapsedSimulationTime = 0d,
			ulong commandSequence = 0,
			DeterministicImmigrantOfferState immigrantOffer = default)
		{
			UseSyntheticRuntime();
			return new DeterministicBaseline(
				new DeterministicBaseline.ClockState(
					tick, elapsedSimulationTime, commandSequence),
				new DeterministicBaseline.RandomStates(
					new DeterministicRandomState(1, 2, 3, 4),
					new DeterministicKRandomState(
						4, 9, Enumerable.Range(0, 56).ToArray()),
					DeterministicImmigrantDecks.Capture()),
				new DeterministicBaseline.WorldState(
					new DeterministicBaseline.AllocatorState(1, 1, null),
					new DeterministicBaseline.PendingState(
						null,
						new DeterministicGamePhase(0f, 0, false),
						immigrantOffer),
					new DeterministicBaseline.WorldDamageState(null, null)),
				CreateRegistrationCommitment());
		}
	}
}
