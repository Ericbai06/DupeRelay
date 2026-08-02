#if DEBUG
using ONI_Together.Misc.World;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.JoinPoints;
using ONI_Together.Networking.States;
namespace ONI_Together.DebugTools.UnitTests
{
	internal static class CanonicalClientEpochTransactionTests
	{
		private readonly struct HostValidationFixture
		{
			internal SyncBarrier Barrier { get; }
			internal CanonicalPeerKey PeerKey { get; }
			internal CanonicalJoinPointIdentity Identity { get; }
			internal CanonicalPostReloadSeal Seal { get; }
			internal CanonicalReloadValidationProof Proof { get; }
			internal DeterministicRegistrationCommitment Commitment { get; }
			internal ulong ReconnectToken { get; }
			internal long OperationGeneration { get; }

			internal HostValidationFixture(
				SyncBarrier barrier,
				CanonicalPeerKey peerKey,
				CanonicalJoinPointIdentity identity,
				CanonicalPostReloadSeal seal,
				CanonicalReloadValidationProof proof,
				DeterministicRegistrationCommitment commitment,
				ulong reconnectToken,
				long operationGeneration)
			{
				Barrier = barrier;
				PeerKey = peerKey;
				Identity = identity;
				Seal = seal;
				Proof = proof;
				Commitment = commitment;
				ReconnectToken = reconnectToken;
				OperationGeneration = operationGeneration;
			}
		}
		[UnitTest(
			name: "Canonical marker and lease open exactly one client epoch before staging",
			category: "JoinPoint")]
		internal static UnitTestResult
			MarkerLeaseOpensSingleClientEpochBeforeLoadScreenStaging()
		{
			WorldLoadReloadDependency originalDependencies =
				PrepareClientEpochFixture(out bool originalTransportHost);
			try
			{
				const long readyGeneration = 41;
				const ulong peerId = 701;
				const long connectionGeneration = 17;
				const ulong leaseCapability = 0xC411UL;
				long canonicalGeneration = readyGeneration + 1;
				CanonicalJoinPointPlan plan = Plan(canonicalGeneration);
				var peerKey = new CanonicalPeerKey(
					peerId, connectionGeneration, canonicalGeneration);
				bool opened = TryOpen(
					readyGeneration,
					peerKey,
					plan,
					leaseCapability,
					out WorldLoadControlPumpLease transaction,
					out string failure);
				bool exact = IsExactOpening(
					opened,
					transaction,
					readyGeneration,
					peerId,
					connectionGeneration,
					leaseCapability,
					out WorldLoadLifecycleStatus lifecycle);
				return exact
					? UnitTestResult.Pass(
						"Exact marker/lease opens one canonical client epoch before native staging")
					: UnitTestResult.Fail(
						$"Client epoch transaction drifted: opened={opened}, "
						+ $"transaction={transaction.IsValid}/"
						+ $"{transaction.OperationGeneration}/"
						+ $"{transaction.CanonicalGeneration}/"
						+ $"{transaction.ReconnectToken}, lifecycle="
						+ $"{lifecycle.OperationGeneration}/{lifecycle.Role}/"
						+ $"{lifecycle.Phase}/{lifecycle.SnapshotGeneration}, "
						+ $"failure={failure}");
			}
			finally
			{
				RestoreClientEpochFixture(
					originalDependencies, originalTransportHost);
			}
		}
		[UnitTest(
			name: "Canonical client epoch rejects stale generation lease and duplicate opening",
			category: "JoinPoint")]
		internal static UnitTestResult
			CanonicalEpochAdmissionFailsClosedAtEveryIdentityBoundary()
		{
			WorldLoadReloadDependency originalDependencies =
				PrepareClientEpochFixture(out bool originalTransportHost);
			try
			{
				const long readyGeneration = 52;
				const ulong peerId = 702;
				const long connectionGeneration = 18;
				const ulong leaseCapability = 0xC412UL;
				long canonicalGeneration = readyGeneration + 1;
				CanonicalJoinPointPlan plan = Plan(canonicalGeneration);
				var peerKey = new CanonicalPeerKey(
					peerId, connectionGeneration, canonicalGeneration);
				bool zeroCapabilityRejected = !TryOpen(
					readyGeneration, peerKey, plan, 0, out _, out _);
				CanonicalJoinPointPlan stalePlan = Plan(readyGeneration);
				var staleKey = new CanonicalPeerKey(
					peerId, connectionGeneration, readyGeneration);
				bool staleGenerationRejected = !TryOpen(
					readyGeneration, staleKey, stalePlan, leaseCapability, out _, out _);
				bool exactOpened = TryOpen(
					readyGeneration, peerKey, plan, leaseCapability, out _, out _);
				bool duplicateRejected = !TryOpen(
					readyGeneration, peerKey, plan, leaseCapability, out _, out _);
				return zeroCapabilityRejected
				       && staleGenerationRejected
				       && exactOpened
				       && duplicateRejected
					? UnitTestResult.Pass(
						"Zero lease, stale generation, and duplicate client epoch opening fail closed")
					: UnitTestResult.Fail(
						$"Client epoch admission accepted an invalid opening: zero="
						+ $"{zeroCapabilityRejected},stale={staleGenerationRejected},"
						+ $"exact={exactOpened},duplicate={duplicateRejected}");
			}
			finally
			{
				RestoreClientEpochFixture(
					originalDependencies, originalTransportHost);
			}
		}
		[UnitTest(
			name: "Canonical client continuation suppresses generic Unready and WorldData baseline",
			category: "JoinPoint")]
		internal static UnitTestResult
			CanonicalContinuationUsesOnlyItsGenerationBoundRoute()
		{
			WorldLoadReloadDependency originalDependencies =
				PrepareClientEpochFixture(out bool originalTransportHost);
			try
			{
				const long readyGeneration = 63;
				long canonicalGeneration = readyGeneration + 1;
				var peerKey = new CanonicalPeerKey(703, 19, canonicalGeneration);
				bool opened = TryOpen(
					readyGeneration,
					peerKey,
					Plan(canonicalGeneration),
					0xC413UL,
					out WorldLoadControlPumpLease transaction,
					out _);
				bool loaded = opened
					&& WorldLoadLifecycleFence.TryRecordSuccessfulLoad(
						WorldLoadRole.ClientCanonicalReload,
						canonicalGeneration,
						generatedWorld: false,
						out WorldLoadLifecycleStatus awaitingSpawn,
						out _)
					&& awaitingSpawn.Phase
					== WorldLoadLifecyclePhase.AwaitingWorldSpawn;
				bool continuing = loaded
					&& WorldLoadLifecycleFence.TryBeginWorldSpawnContinuation(
						out WorldLoadLifecycleStatus continuation,
						out _)
					&& continuation.Phase == WorldLoadLifecyclePhase.Continuing;
				bool genericRouteSuppressed = continuing
					&& !ReadyManager.ShouldSendGenericReadyStatus(
						ClientReadyState.Unready)
					&& !GameClient.ShouldRequestWorldBaseline(
						isInGame: true,
						reconnectToken: transaction.ReconnectToken,
						snapshotGeneration: canonicalGeneration);
				bool awaitingTail = genericRouteSuppressed
					&& WorldLoadLifecycleFence.TryAdvanceCanonicalContinuation(
						transaction.OperationGeneration,
						WorldLoadRole.ClientCanonicalReload,
						out _)
					&& WorldLoadLifecycleFence.Current.Phase
					== WorldLoadLifecyclePhase.AwaitingTailReplay;
				bool completed = awaitingTail
					&& WorldLoadLifecycleFence.TryCompleteCanonicalReload(
						transaction.OperationGeneration,
						WorldLoadRole.ClientCanonicalReload,
						out _)
					&& WorldLoadLifecycleFence.Current.Phase
					== WorldLoadLifecyclePhase.Completed;
				return completed
					? UnitTestResult.Pass(
						"Canonical lifecycle follows Loading to spawn, continuation, tail replay, and completion without generic fallback")
					: UnitTestResult.Fail(
						$"Canonical continuation route drifted: opened={opened},loaded="
						+ $"{loaded},continuing={continuing},suppressed="
						+ $"{genericRouteSuppressed},tail={awaitingTail},"
						+ $"completed={completed},phase="
						+ WorldLoadLifecycleFence.Current.Phase);
			}
			finally
			{
				RestoreClientEpochFixture(
					originalDependencies, originalTransportHost);
			}
		}
		[UnitTest(
			name: "Canonical ReloadValidated and BaselineValidated accept only the exact G plus one proof",
			category: "JoinPoint")]
		internal static UnitTestResult
			HostValidationLedgerCarriesOnlyTheCanonicalEpoch()
		{
			const long canonicalGeneration = 75;
			if (!TryCreateHostValidationFixture(
					canonicalGeneration, out HostValidationFixture fixture)
				|| !TryCreateIdentity(
					Plan(canonicalGeneration - 1),
					out CanonicalJoinPointIdentity staleIdentity))
			{
				return UnitTestResult.Fail(
					"Could not construct the real canonical validation ledger fixture");
			}
			var staleKey = new CanonicalPeerKey(
				fixture.PeerKey.FrozenPeerId,
				fixture.PeerKey.PreCutConnectionGeneration,
				canonicalGeneration - 1);
			CanonicalReloadValidationProof staleGeneration =
				CreateValidationProof(
					staleKey,
					staleIdentity,
					fixture.Seal,
					fixture.Proof.LeaseCapability,
					fixture.ReconnectToken,
					fixture.Proof.CopyLoadedLocalSaveSha256());
			CanonicalReloadValidationProof staleCapability =
				CreateValidationProof(
					fixture.PeerKey,
					fixture.Identity,
					fixture.Seal,
					fixture.Proof.LeaseCapability + 1,
					fixture.ReconnectToken,
					fixture.Proof.CopyLoadedLocalSaveSha256());
			CanonicalReloadValidationProof zeroToken =
				CreateValidationProof(
					fixture.PeerKey,
					fixture.Identity,
					fixture.Seal,
					fixture.Proof.LeaseCapability,
					0,
					fixture.Proof.CopyLoadedLocalSaveSha256());
			bool invalidReloadsRejected =
				!fixture.Barrier.TryAcceptCanonicalReloadValidated(
					staleGeneration,
					fixture.Identity,
					fixture.Seal,
					fixture.OperationGeneration)
				&& !fixture.Barrier.TryAcceptCanonicalReloadValidated(
					staleCapability,
					fixture.Identity,
					fixture.Seal,
					fixture.OperationGeneration)
				&& !fixture.Barrier.TryAcceptCanonicalReloadValidated(
					zeroToken,
					fixture.Identity,
					fixture.Seal,
					fixture.OperationGeneration);
			bool reloadAccepted = fixture.Barrier
				.TryAcceptCanonicalReloadValidated(
					fixture.Proof,
					fixture.Identity,
					fixture.Seal,
					fixture.OperationGeneration);
			bool baselineAccepted = reloadAccepted
				&& fixture.Barrier.TryResumeWorldBaselineFromTailReceipt(
					fixture.PeerKey.FrozenPeerId,
					canonicalGeneration,
					fixture.PeerKey.PreCutConnectionGeneration,
					fixture.Commitment)
				&& !fixture.Barrier.RecordClientReadyCommitProof(
					fixture.PeerKey.FrozenPeerId,
					canonicalGeneration - 1,
					new ClientReadyCommitProof(
						canonicalGeneration - 1, fixture.Commitment))
				&& fixture.Barrier.RecordClientReadyCommitProof(
					fixture.PeerKey.FrozenPeerId,
					canonicalGeneration,
					new ClientReadyCommitProof(
						canonicalGeneration, fixture.Commitment));
			var candidates = fixture.Barrier.GetCanonicalReplayCandidates(
				canonicalGeneration);
			bool exactCandidate = candidates.Count == 1
				&& candidates[0].SnapshotGeneration == canonicalGeneration
				&& candidates[0].ReconnectToken == fixture.ReconnectToken
				&& candidates[0].ConnectionGeneration
				== fixture.PeerKey.PreCutConnectionGeneration;
			return invalidReloadsRejected && baselineAccepted && exactCandidate
				? UnitTestResult.Pass(
					"Host ReloadValidated and BaselineValidated ledger accepts only exact G plus one proofs; live packet dispatch remains the runtime gate")
				: UnitTestResult.Fail(
					$"Host canonical validation drifted: invalid="
					+ $"{invalidReloadsRejected},reload={reloadAccepted},"
					+ $"baseline={baselineAccepted},candidate={exactCandidate}");
		}
		private static bool TryOpen(
			long readyGeneration,
			CanonicalPeerKey peerKey,
			CanonicalJoinPointPlan plan,
			ulong leaseCapability,
			out WorldLoadControlPumpLease transaction,
			out string failure)
			=> CanonicalReloadController.TryOpenClientCanonicalEpoch(
				readyGeneration,
				peerKey,
				plan,
				leaseCapability,
				out transaction,
				out failure);
		private static bool IsExactOpening(
			bool opened,
			WorldLoadControlPumpLease transaction,
			long readyGeneration,
			ulong peerId,
			long connectionGeneration,
			ulong leaseCapability,
			out WorldLoadLifecycleStatus lifecycle)
		{
			lifecycle = WorldLoadLifecycleFence.Current;
			long canonicalGeneration = readyGeneration + 1;
			return opened
			       && transaction.IsValid
			       && transaction.CanonicalGeneration == canonicalGeneration
			       && transaction.LeaseCapability == leaseCapability
			       && transaction.PeerId == peerId
			       && transaction.ConnectionGeneration == connectionGeneration
			       && ReadyManager.ClientSnapshotGeneration == canonicalGeneration
			       && ReadyManager.ReconnectToken == transaction.ReconnectToken
			       && transaction.ReconnectToken != 0
			       && lifecycle.OperationGeneration == transaction.OperationGeneration
			       && lifecycle.Role == WorldLoadRole.ClientCanonicalReload
			       && lifecycle.Phase == WorldLoadLifecyclePhase.Loading
			       && lifecycle.SnapshotGeneration == canonicalGeneration
			       && !GameClient.ShouldRequestWorldBaseline(
				       isInGame: true,
				       reconnectToken: transaction.ReconnectToken,
				       snapshotGeneration: readyGeneration);
		}
		private static bool TryCreateHostValidationFixture(
			long canonicalGeneration, out HostValidationFixture fixture)
		{
			fixture = default;
			const ulong peerId = 704;
			const long connectionGeneration = 20;
			const long operationGeneration = 61;
			const ulong leaseCapability = 0xC414UL;
			const ulong reconnectToken = 0xD715UL;
			var peerKey = new CanonicalPeerKey(
				peerId, connectionGeneration, canonicalGeneration);
			CanonicalJoinPointPlan plan = Plan(canonicalGeneration);
			byte[] localSaveSha256 = Digest(0x31);
			if (!TryCreateIdentity(plan, out CanonicalJoinPointIdentity identity)
				|| !TryCreateSemanticSeal(out CanonicalPostReloadSeal seal))
				return false;
			CanonicalReloadValidationProof proof = CreateValidationProof(
				peerKey, identity, seal, leaseCapability, reconnectToken,
				localSaveSha256);
			DeterministicRegistrationCommitment commitment =
				Protocol12DeterministicFixture.CreateRegistrationCommitment(
					"canonical-client-epoch|baseline-validated|fixture");
			var barrier = new SyncBarrier();
			bool prepared = barrier.Add(peerId, isPaused: false)
				&& barrier.RegisterCanonicalPeerReload(
					peerId, canonicalGeneration, connectionGeneration)
				&& barrier.BindCanonicalReloadLease(
					peerKey, leaseCapability, operationGeneration)
				&& barrier.TryAcceptCanonicalLoading(
					peerId,
					connectionGeneration,
					new CanonicalReloadLoadingProof(
						leaseCapability,
						peerKey,
						reconnectToken,
						peerId,
						connectionGeneration,
						localSaveSha256),
					clientReceiveCapability: 0xE816UL,
					observedHostConnectionGeneration: 21);
			if (!prepared || !proof.IsValid || !commitment.IsValid)
				return false;
			fixture = new HostValidationFixture(
				barrier, peerKey, identity, seal, proof, commitment,
				reconnectToken, operationGeneration);
			return true;
		}
		private static CanonicalReloadValidationProof CreateValidationProof(
			CanonicalPeerKey peerKey,
			CanonicalJoinPointIdentity identity,
			CanonicalPostReloadSeal seal,
			ulong leaseCapability,
			ulong reconnectToken,
			byte[] localSaveSha256)
			=> new(
				leaseCapability,
				peerKey,
				reconnectToken,
				peerKey.FrozenPeerId,
				peerKey.PreCutConnectionGeneration,
				localSaveSha256,
				identity.CopyStableBaselineCommitment(),
				seal,
				CanonicalTailCommitment.CreateGenesis(identity));
		private static bool TryCreateIdentity(
			CanonicalJoinPointPlan plan,
			out CanonicalJoinPointIdentity identity)
			=> CanonicalJoinPointIdentity.TryCreate(
				plan, Digest(0x11), Digest(0x51), out identity);

		private static bool TryCreateSemanticSeal(
			out CanonicalPostReloadSeal seal)
		{
			seal = default;
			return SnapshotGridSeal.TryCreate(
				       SnapshotGridSeal.CurrentSchemaVersion,
				       width: 2,
				       height: 2,
				       cellCount: 4,
				       validCellCount: 4,
				       Digest(0x36),
				       out SnapshotGridSeal grid)
			       && NetworkIdentityRegistry.LifecycleSeal.TryCreate(
				       NetworkIdentityRegistry.LifecycleSeal.CurrentSchemaVersion,
				       entryCount: 1,
				       liveCount: 1,
				       tombstoneCount: 0,
				       revisionCursor: 1,
				       Digest(0x63),
				       out NetworkIdentityRegistry.LifecycleSeal lifecycle)
			       && (seal = new CanonicalPostReloadSeal(grid, lifecycle)).IsValid;
		}

		private static CanonicalJoinPointPlan Plan(long generation)
			=> new(
				generation,
				cutTick: 900,
				cutSequence: 1200,
				markerFrameOrdinal: 1800,
				ProtocolCompatibility.CurrentProtocolVersion,
				ProtocolCompatibility.GameBuild);

		private static byte[] Digest(byte seed)
		{
			var digest = new byte[CanonicalJoinPointIdentity.Sha256Length];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = unchecked((byte)(seed + index));
			return digest;
		}

		private static WorldLoadReloadDependency PrepareClientEpochFixture(
			out bool originalTransportHost)
		{
			WorldLoadReloadDependency originalDependencies =
				WorldLoadSymmetricReloadDependencies.Installed;
			originalTransportHost = MultiplayerSession.IsTransportHost;
			MultiplayerSession.SetTransportHost(false);
			CanonicalReloadController.ResetSessionState();
			ReadyManager.ResetSessionState();
			ClearWorldLoadLifecycle();
			WorldLoadSymmetricReloadDependencies.ResetForTests();
			WorldLoadSymmetricReloadDependencies.MarkInstalled(
				WorldLoadReloadDependency.All);
			return originalDependencies;
		}

		private static void RestoreClientEpochFixture(
			WorldLoadReloadDependency originalDependencies,
			bool originalTransportHost)
		{
			CanonicalReloadController.ResetSessionState();
			ReadyManager.ResetSessionState();
			ClearWorldLoadLifecycle();
			WorldLoadSymmetricReloadDependencies.ResetForTests();
			if (originalDependencies != WorldLoadReloadDependency.None)
				WorldLoadSymmetricReloadDependencies.MarkInstalled(
					originalDependencies);
			MultiplayerSession.SetTransportHost(originalTransportHost);
		}

		private static void ClearWorldLoadLifecycle()
		{
			if (WorldLoadLifecycleFence.Current.IsActive)
				WorldLoadLifecycleFence.TryFailCurrent(
					"canonical client epoch unit-test cleanup", out _);
			WorldLoadLifecycleFence.TryClearAfterNetworkTeardown(out _);
		}
	}
}
#endif
