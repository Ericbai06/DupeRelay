using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Networking.Packets.Social;
using ONI_Together.Networking.Packets.Tools.Build;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicSyncBoundaryTests
	{
		private static UnityEngine.Random.State _shimRandomState;
		[UnitTest(name: "Active deterministic simulation rejects stale baseline and command gap", category: "Determinism")]
		public static UnitTestResult ActiveSimulationRejectsInvalidBaselineAndCommandGap()
		{
			// Given
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(true);
				DeterministicBaseline baseline =
					Protocol12DeterministicFixture.CreateBaseline(tick: 4);
				var invalidBaseline = new DeterministicBaseline(
					new DeterministicBaseline.ClockState(4, 0d, 0),
					new DeterministicBaseline.RandomStates(
						new DeterministicRandomState(0, 0, 0, 0), default,
						DeterministicImmigrantDecks.Capture()),
					new DeterministicBaseline.WorldState(
						new DeterministicBaseline.AllocatorState(1, 1, null),
							new DeterministicBaseline.PendingState(
								null,
								new DeterministicGamePhase(0f, 0, false),
								default),
							new DeterministicBaseline.WorldDamageState(null, null)),
						Protocol12DeterministicFixture
							.CreateRegistrationCommitment());
				// When
				bool applied = DeterministicSimulation.ApplyBaseline(1, baseline);
				bool staleAccepted = DeterministicSimulation.ApplyBaseline(1, baseline);
					bool invalidAccepted = DeterministicSimulation.ApplyBaseline(2, invalidBaseline);
					int packetId = PacketRegistry.GetPacketId(new BuildRequestPacket());
					CommandAdmissionResult gap = DeterministicSimulation.AcceptCommand(
						new DeterministicCommand(5, 2, 91, packetId, Array.Empty<byte>()));
					DeterministicBaseline afterReject = DeterministicSimulation.CaptureBaseline();
					CommandAdmissionResult contiguous = DeterministicSimulation.AcceptCommand(
						new DeterministicCommand(5, 1, 91, packetId, Array.Empty<byte>()));
				// Then
				if (true != DeterministicSimulation.Active || true != applied
				    || false != staleAccepted || false != invalidAccepted
				    || CommandAdmissionResult.SequenceGap != gap
				    || 0UL != afterReject.CommandSequence
				    || CommandAdmissionResult.Invalid != contiguous)
					return UnitTestResult.Fail(
						"Active deterministic simulation accepted stale RNG baseline or crossed a command gap");
				return UnitTestResult.Pass(
					"Active simulation rejects invalid baselines and gaps without advancing timeline state");
			}
			finally
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(
			name: "Client baseline commit restores allocator after world materialization",
			category: "Determinism")]
		public static UnitTestResult ClientBaselineCommitRestoresAllocatorAfterWorldMaterialization()
		{
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			(int nextNetId, ulong nextLifecycleRevision) originalAllocator =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			const int baselineNextNetId = 71;
			const ulong baselineNextLifecycleRevision = 83;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(false);
				DeterministicBaseline template =
					Protocol12DeterministicFixture.CreateBaseline(tick: 4);
				var baseline = new DeterministicBaseline(
					new DeterministicBaseline.ClockState(
						template.Tick,
						template.ElapsedSimulationTime,
						template.CommandSequence),
					new DeterministicBaseline.RandomStates(
						template.RandomState,
						template.KRandomState,
						template.ImmigrantDecks),
					new DeterministicBaseline.WorldState(
						new DeterministicBaseline.AllocatorState(
							baselineNextNetId,
							baselineNextLifecycleRevision,
							template.EntityManifest),
						new DeterministicBaseline.PendingState(
							template.PendingCommands,
							template.GamePhase,
							template.ImmigrantOffer),
							new DeterministicBaseline.WorldDamageState(
								template.WorldDamageTasks,
								template.WorldDamageSuppression)),
						template.RegistrationCommitment);
				bool applied = DeterministicSimulation.ApplyBaseline(1, baseline);
				NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
					999, 1001);
				bool committed = DeterministicSimulation.CommitBaseline(1);
				(int nextNetId, ulong nextLifecycleRevision) committedAllocator =
					NetworkIdentityRegistry.CaptureDeterministicAllocatorState();

				return applied
				       && committed
				       && committedAllocator.nextNetId == baselineNextNetId
				       && committedAllocator.nextLifecycleRevision
				       == baselineNextLifecycleRevision
					? UnitTestResult.Pass(
						"Final baseline commit discards allocator drift introduced while world chunks materialize")
					: UnitTestResult.Fail(
						$"Baseline allocator drift survived commit: applied={applied}, "
						+ $"committed={committed}, next={committedAllocator.nextNetId}, "
						+ $"lifecycle={committedAllocator.nextLifecycleRevision}");
			}
			finally
			{
				DeterministicSimulation.Reset();
				NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
					originalAllocator.nextNetId,
					originalAllocator.nextLifecycleRevision);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(
			name: "Client baseline publishes allocator high-water after binding reconstructed roots",
			category: "Determinism")]
		public static UnitTestResult
			ClientBaselinePublishesAllocatorAfterReconstructedRootBinding()
		{
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			(int nextNetId, ulong nextLifecycleRevision) originalAllocator =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			const int baselineNextNetId = 71;
			const ulong baselineNextLifecycleRevision = 83;
			var gameObject = new UnityEngine.GameObject(
				"BaselineReconstructedAllocatorBoundary");
			KPrefabID prefab = gameObject.AddComponent<KPrefabID>();
			prefab.PrefabTag = new Tag("StarmapHexCellInventory");
			prefab.InstanceID = -1_902_731_001;
			SaveLoadRoot root = gameObject.AddComponent<SaveLoadRoot>();
			NetworkIdentity identity =
				gameObject.AddComponent<NetworkIdentity>();
			identity.NetId = 5_000;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(false);
				DeterministicBaseline template =
					Protocol12DeterministicFixture.CreateBaseline(tick: 4);
				DeterministicEntityRegistry.SetLiveRootsForTests(
					() => new[] { root });
				var baseline = new DeterministicBaseline(
					new DeterministicBaseline.ClockState(
						template.Tick,
						template.ElapsedSimulationTime,
						template.CommandSequence),
					new DeterministicBaseline.RandomStates(
						template.RandomState,
						template.KRandomState,
						template.ImmigrantDecks),
					new DeterministicBaseline.WorldState(
						new DeterministicBaseline.AllocatorState(
							baselineNextNetId,
							baselineNextLifecycleRevision,
							Array.Empty<DeterministicEntityManifestEntry>()),
						new DeterministicBaseline.PendingState(
							template.PendingCommands,
							template.GamePhase,
							template.ImmigrantOffer),
						new DeterministicBaseline.WorldDamageState(
							template.WorldDamageTasks,
							template.WorldDamageSuppression)),
					template.RegistrationCommitment);

				bool applied =
					DeterministicSimulation.ApplyBaseline(1, baseline);
				(int nextNetId, ulong nextLifecycleRevision) allocator =
					NetworkIdentityRegistry
						.CaptureDeterministicAllocatorState();
				bool deferredForLifecycle =
					identity.NetId == baselineNextNetId
					&& identity.RequiresExistingBinding
					&& !NetworkIdentityRegistry.IsRegistered(
						identity, identity.NetId);
				return applied
				       && allocator.nextNetId == baselineNextNetId + 1
				       && allocator.nextLifecycleRevision
				       == baselineNextLifecycleRevision
				       && deferredForLifecycle
					? UnitTestResult.Pass(
						"Existing reconstructed roots bind at the authority floor before the new-spawn allocator publishes the resolved high-water")
					: UnitTestResult.Fail(
						$"Baseline allocator published before reconstructed "
						+ $"binding completed: applied={applied},netId="
						+ $"{identity.NetId},requiresExisting="
						+ $"{identity.RequiresExistingBinding},registered="
						+ $"{NetworkIdentityRegistry.IsRegistered(identity, identity.NetId)},"
						+ $"allocator={allocator.nextNetId}/"
						+ $"{allocator.nextLifecycleRevision}");
			}
			finally
			{
				DeterministicSimulation.Reset();
				NetworkIdentityRegistry.Unregister(identity, identity.NetId);
				NetworkIdentityRegistry.UntrackUnassigned(identity);
				UnityEngine.Object.DestroyImmediate(gameObject);
				NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
					originalAllocator.nextNetId,
					originalAllocator.nextLifecycleRevision);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(
			name: "Client baseline rejects a locally canonical but different registration universe",
			category: "Determinism")]
		public static UnitTestResult
			ClientBaselineRejectsDifferentRegistrationUniverse()
		{
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(false);
				DeterministicBaseline baseline =
					Protocol12DeterministicFixture.CreateBaseline(tick: 4);
				bool applied =
					DeterministicSimulation.ApplyBaseline(1, baseline);
				DeterministicRegistrationCommitment different =
					Protocol12DeterministicFixture
						.CreateRegistrationCommitment(
							"synthetic:other-root|.|state-machine|Fixture");
				DeterministicSimBucketPhase
					.SetRegistrationCommitmentProviderForTests(
						() => different);

				bool committed =
					DeterministicSimulation.CommitBaseline(1);
				string failure =
					DeterministicSimulation.LastBaselineCommitmentFailure;
				return applied
				       && !committed
				       && !DeterministicSimulation.Active
				       && failure.Contains(
					       "registration membership differs",
					       StringComparison.Ordinal)
					? UnitTestResult.Pass(
						"Ready activation is blocked when both layouts are locally canonical but their committed membership differs")
					: UnitTestResult.Fail(
						$"Registration-universe mismatch crossed baseline commit: "
						+ $"applied={applied},committed={committed},"
						+ $"active={DeterministicSimulation.Active},"
						+ $"failure={failure}");
			}
			finally
			{
				DeterministicSimulation.Reset();
				DeterministicSimBucketPhase.ResetTestOverrides();
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(
			name: "Baseline admission identity rejects stale connection and session pairs",
			category: "Determinism")]
		public static UnitTestResult BaselineAdmissionIdentityIsExact()
		{
			const long snapshot = 13;
			DispatchContext steamContext =
				DispatchContext.FromSteamworks(41, true, 7);
			DispatchContext staleSteamContext =
				DispatchContext.FromSteamworks(41, true, 8);
			DispatchContext lanContext =
				DispatchContext.FromRiptide(41, true, 7, 11);
			DispatchContext staleLanContext =
				DispatchContext.FromRiptide(41, true, 7, 12);
			bool steamCreated =
				DeterministicBaselineAdmissionIdentity.TryCreate(
					snapshot, steamContext, out var steam);
			bool staleSteamCreated =
				DeterministicBaselineAdmissionIdentity.TryCreate(
					snapshot, staleSteamContext, out var staleSteam);
			bool lanCreated =
				DeterministicBaselineAdmissionIdentity.TryCreate(
					snapshot, lanContext, out var lan);
			bool staleLanCreated =
				DeterministicBaselineAdmissionIdentity.TryCreate(
					snapshot, staleLanContext, out var staleLan);
			bool created = steamCreated && staleSteamCreated
			               && lanCreated && staleLanCreated;
			bool invalidRejected =
				!DeterministicBaselineAdmissionIdentity.TryCreate(
					snapshot,
					new DispatchContext(41, true, 7),
					out _)
				&& !DeterministicBaselineAdmissionIdentity.TryCreate(
					snapshot,
					DispatchContext.FromRiptide(41, true, 7, 0),
					out _)
				&& !DeterministicBaselineAdmissionIdentity.TryCreate(
					snapshot,
					DispatchContext.FromSteamworks(41, false, 7),
					out _);
			bool exact =
				created
				&& steam != staleSteam
				&& lan != staleLan
				&& steam != lan
				&& DeterministicBaselineAdmissionIdentity.TryCreate(
					snapshot,
					steamContext.AsVerifiedHostBroadcast(),
					out var derivedSteam)
				&& steam == derivedSteam
				&& DeterministicBaselineAdmissionIdentity
					.CreateSyntheticForTests(snapshot).IsValid;
			return created && invalidRejected && exact
				? UnitTestResult.Pass(
					"Typed baseline admission binds transport, sender, snapshot, connection generation, and LAN epoch exactly")
				: UnitTestResult.Fail(
					$"Typed baseline admission identity drifted: created="
					+ $"{created},invalidRejected={invalidRejected},exact={exact}");
		}

		[UnitTest(
			name: "Baseline cancellation clears deferred and terminal admission evidence",
			category: "Determinism")]
		public static UnitTestResult
			BaselineCancellationClearsAllAdmissionEvidence()
		{
			const long snapshot = 19;
			DispatchContext originalContext =
				DispatchContext.FromSteamworks(41, true, 7);
			DispatchContext replacementContext =
				DispatchContext.FromSteamworks(41, true, 8);
			try
			{
				if (!DeterministicBaselineAdmissionIdentity.TryCreate(
					    snapshot,
					    originalContext,
					    out var original)
				    || !DeterministicBaselineAdmissionIdentity.TryCreate(
					    snapshot,
					    replacementContext,
					    out var replacement)
				    || !DeterministicBaselinePacket
					    .SeedAdmissionStateForTests(
						    snapshot, originalContext))
					return UnitTestResult.Fail(
						"Could not arrange typed baseline admission evidence");
				bool exactShortcut =
					DeterministicBaselinePacket
						.IsTransferShortcutForTests(original);
				bool replacementDidNotReuse =
					!DeterministicBaselinePacket
						.IsTransferShortcutForTests(replacement);
				DeterministicBaselinePacket.CancelAdmission(snapshot + 1);
				bool unrelatedCancelPreserved =
					DeterministicBaselinePacket
						.HasAdmissionStateForTests(original);
				DeterministicBaselinePacket.CancelAdmission(snapshot);
				bool exactCancelCleared =
					!DeterministicBaselinePacket
						.HasAdmissionStateForTests(original);
				return exactShortcut
				       && replacementDidNotReuse
				       && unrelatedCancelPreserved
				       && exactCancelCleared
					? UnitTestResult.Pass(
						"Completed, deferred, and collector state are keyed by exact admission and cleared by its cancellation")
					: UnitTestResult.Fail(
						$"Baseline cancellation leaked typed evidence: exact="
						+ $"{exactShortcut},replacement="
						+ $"{replacementDidNotReuse},unrelated="
						+ $"{unrelatedCancelPreserved},cleared="
						+ $"{exactCancelCleared}");
			}
			finally
			{
				DeterministicBaselinePacket.ResetDeferred();
			}
		}

		[UnitTest(
			name: "Failed baseline apply rolls back before publishing admission",
			category: "Determinism")]
		public static UnitTestResult
			FailedBaselineApplyDoesNotPublishPendingAdmission()
		{
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			(int nextNetId, ulong nextLifecycleRevision) originalAllocator =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			bool observedPublishedAdmission = false;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(false);
				NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
					401, 409);
				DeterministicBaseline baseline =
					Protocol12DeterministicFixture.CreateBaseline(tick: 4);
				DeterministicSimulation.SetBaselinePostRestoreGateForTests(
					() =>
					{
						observedPublishedAdmission =
							DeterministicSimulation
								.PendingBaselineAdmissionIdentity.IsValid;
						return false;
					});

				bool applied =
					DeterministicSimulation.ApplyBaseline(23, baseline);
				(int nextNetId, ulong nextLifecycleRevision) allocator =
					NetworkIdentityRegistry
						.CaptureDeterministicAllocatorState();
				bool clean =
					!applied
					&& !observedPublishedAdmission
					&& !DeterministicSimulation
						.PendingBaselineAdmissionIdentity.IsValid
					&& !DeterministicSimulation
						.ActiveBaselineAdmissionIdentity.IsValid
					&& !DeterministicSimulation.HasBaseline(23)
					&& !DeterministicSimulation.Active
					&& DeterministicSimulation.CurrentTick == 0
					&& allocator.nextNetId == 401
					&& allocator.nextLifecycleRevision == 409;
				return clean
					? UnitTestResult.Pass(
						"A post-restore failure leaves no pending admission and restores allocator state")
					: UnitTestResult.Fail(
						$"Failed baseline apply leaked state: applied={applied},"
						+ $"observedPublished={observedPublishedAdmission},"
						+ $"pending={DeterministicSimulation.PendingBaselineAdmissionIdentity},"
						+ $"active={DeterministicSimulation.ActiveBaselineAdmissionIdentity},"
						+ $"tick={DeterministicSimulation.CurrentTick},"
						+ $"allocator={allocator.nextNetId}/"
						+ $"{allocator.nextLifecycleRevision}");
			}
			finally
			{
				DeterministicSimulation.Reset();
				NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
					originalAllocator.nextNetId,
					originalAllocator.nextLifecycleRevision);
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		[UnitTest(
			name: "Registration admission failure freezes once instead of throwing every frame",
			category: "Determinism")]
		public static UnitTestResult RegistrationFailureFreezesOnce()
		{
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			ulong originalHostId = MultiplayerSession.HostUserID;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(true);
				MultiplayerSession.HostUserID = 1;
				Protocol12DeterministicFixture.UseSyntheticRuntime();
					DeterministicSimulation.StartHost(29, 0);
					DeterministicSimulation
						.SuppressDesyncSideEffectsForTests();
					DeterministicSimBucketPhase
					.SetRegistrationCursorProviderForTests(
						static () => false);

					bool first = DeterministicSimulation
						.TryAdmitRegistrationInvariantForTick();
					string firstReason = DeterministicSimulation.DesyncReason;
					bool second = DeterministicSimulation
						.TryAdmitRegistrationInvariantForTick();
				string secondReason = DeterministicSimulation.DesyncReason;
				return !first
				       && !second
				       && DeterministicSimulation.IsDesynced
				       && firstReason.Length > 0
				       && firstReason == secondReason
					? UnitTestResult.Pass(
						"The first registration failure records a terminal desync and later frames remain frozen without a new exception path")
					: UnitTestResult.Fail(
						$"Registration failure did not freeze once: first={first},"
						+ $"second={second},desynced="
						+ $"{DeterministicSimulation.IsDesynced},"
						+ $"same={firstReason == secondReason}");
			}
			finally
			{
				DeterministicSimulation.Reset();
				DeterministicSimBucketPhase.ResetTestOverrides();
				MultiplayerSession.HostUserID = originalHostId;
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}
		[UnitTest(
			name: "Client deterministic tick restores random state and authority",
			category: "Determinism",
			headlessUnsupportedReason: "Requires Unity Random native state calls")]
		public static UnitTestResult ClientTickRestoresRandomStateAndAuthority()
		{
			// Given
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			UnityEngine.Random.State originalRandomState = _shimRandomState;
			var harmony = new Harmony("oni-together.tests.deterministic-random");
			try
			{
				int patchedRandomBoundaries = PatchUnityRandomCalls(harmony);
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				_shimRandomState = CreateRandomState(0x13572468);
				UnityEngine.Random.State expectedInterfaceState = _shimRandomState;
				MultiplayerSession.SetTransportHost(true);
				Protocol12DeterministicFixture.UseSyntheticRuntime();
				DeterministicSimulation.StartHost(0x24681357UL, 0);
				DeterministicBaseline baseline = DeterministicSimulation.CaptureBaseline();
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(false);
				bool applied = DeterministicSimulation.ApplyBaseline(1, baseline);
				bool committed = DeterministicSimulation.CommitBaseline(1);
				DeterministicSimulation.ObserveHostOpinion(
					new DeterministicSyncOpinion(1, 0, 1, 0.05f));
				// When
				bool advanced = DeterministicSimulation.BeforeSimulationTick(0.05f);
				bool enteredSimulation = DeterministicSimulation.IsSimulating;
				bool preservedClient = MultiplayerSession.IsClient;
				bool preservedTransportRole = !MultiplayerSession.IsTransportHost;
				bool suppressed;
				using (DeterministicCommandContext.Enter(17))
					suppressed = DeterministicSimulation.SuppressDuplicateCommandOutput(
						new ChatMessagePacket());
				long runningTick = DeterministicSimulation.CurrentTick;
				_shimRandomState = CreateRandomState(unchecked((int)0xDEADBEEF));
				DeterministicSimulation.AfterSimulationTick();
				UnityEngine.Random.State actualInterfaceState = _shimRandomState;
				bool exitedSimulation = !DeterministicSimulation.IsSimulating;
				bool retainedTransportClient =
					!MultiplayerSession.IsTransportHost;
				bool retainedLogicalClient = MultiplayerSession.IsClient;
				bool commandScopeEnded =
					!DeterministicSimulation.SuppressDuplicateCommandOutput(
						new ChatMessagePacket());
				bool restoredInterfaceRandom =
					SameUnityRandomState(
						expectedInterfaceState, actualInterfaceState);
				// Then
				if (patchedRandomBoundaries == 0
				    || true != applied || true != committed || true != advanced
				    || true != enteredSimulation
				    || true != preservedClient || true != preservedTransportRole || true != suppressed
				    || 1L != runningTick || !exitedSimulation
				    || !retainedTransportClient || !retainedLogicalClient
				    || !commandScopeEnded || !restoredInterfaceRandom)
					return UnitTestResult.Fail(
						"Client tick boundary drifted: "
						+ $"patchedRandomBoundaries={patchedRandomBoundaries}, "
						+ $"applied={applied}, committed={committed}, advanced={advanced}, "
						+ $"entered={enteredSimulation}, preservedClient={preservedClient}, "
						+ $"preservedTransportRole={preservedTransportRole}, "
						+ $"suppressedInScope={suppressed}, tick={runningTick}, "
						+ $"exited={exitedSimulation}, retainedTransportClient={retainedTransportClient}, "
						+ $"retainedLogicalClient={retainedLogicalClient}, "
						+ $"commandScopeEnded={commandScopeEnded}, "
						+ $"restoredInterfaceRandom={restoredInterfaceRandom}");
				return UnitTestResult.Pass(
					"Client tick preserves transport role, scopes duplicate output, and restores interface RNG");
			}
			finally
			{
				DeterministicSimulation.Reset();
				_shimRandomState = originalRandomState;
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
				harmony.UnpatchAll(harmony.Id);
			}
		}
		[UnitTest(name: "Deterministic command wire rejects malformed bounds", category: "Networking")]
		public static UnitTestResult CommandWireRejectsMalformedBounds()
		{
			// Given
			var packet = new DeterministicCommandPacket();
			int packetId = PacketRegistry.GetPacketId(new ChatMessagePacket());

			// When
			bool negativeTick = RejectsWire(packet, writer =>
				WriteCommandWire(writer, -1, 1, 81, packetId, 0));
			bool zeroSequence = RejectsWire(new DeterministicCommandPacket(), writer =>
				WriteCommandWire(writer, 1, 0, 81, packetId, 0));
			bool oversizedPayload = RejectsWire(new DeterministicCommandPacket(), writer =>
				WriteCommandWire(
					writer, 1, 1, 81, packetId,
					DeterministicCommandPacket.MaxPayloadBytes + 1));
			bool truncatedControlOnly = RejectsWire(new DeterministicCommandPacket(), writer =>
				WriteCommandWire(writer, 1, 1, 81, packetId, 0, writeControlOnly: false));

			// Then
			if (true != negativeTick || true != zeroSequence || true != oversizedPayload
			    || true != truncatedControlOnly)
				return UnitTestResult.Fail(
					"Command wire accepted malformed bounds or a truncated control-only marker");
			return UnitTestResult.Pass(
				"Command deserialization rejects malformed scheduling, payload bounds, and truncated control state");
		}

		[UnitTest(
			name: "Ready replay admits only contiguous host opinions beyond live window",
			category: "Determinism")]
		public static UnitTestResult ReadyReplayHostOpinionWindowIsCommittedAndContiguous()
		{
			bool originalSession = MultiplayerSession.InSession;
			bool originalHost = MultiplayerSession.IsTransportHost;
			try
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.InSession = true;
				MultiplayerSession.SetTransportHost(false);
				const long baselineTick = 10;
				DeterministicBaseline baseline =
					Protocol12DeterministicFixture.CreateBaseline(tick: baselineTick);
				if (!DeterministicSimulation.ApplyBaseline(1, baseline)
				    || !DeterministicSimulation.CommitBaseline(1)
				    || !DeterministicSimulation.BeginReadyReplayHostOpinionWindow(
					    DeterministicSimulation.MaxBufferedHostOpinionTicks + 2))
					return UnitTestResult.Fail(
						"Could not arrange the committed Ready replay opinion window");
				for (long tick = baselineTick + 1;
				     tick <= baselineTick
				             + DeterministicSimulation.MaxBufferedHostOpinionTicks + 2;
				     tick++)
					DeterministicSimulation.ObserveHostOpinion(
						new DeterministicSyncOpinion(
							tick, 0, unchecked((ulong)tick),
							DeterministicSimulation.ProtocolSimulationDeltaTime));
				DeterministicSimulation.EndReadyReplayHostOpinionWindow();
				if (DeterministicSimulation.IsDesynced)
					return UnitTestResult.Fail(
						"A committed contiguous Ready replay was constrained by the live receive window");

					DeterministicSimulation.Reset();
					MultiplayerSession.SetTransportHost(false);
					Protocol12DeterministicFixture.UseSyntheticRuntime();
					if (!DeterministicSimulation.ApplyBaseline(1, baseline)
				    || !DeterministicSimulation.CommitBaseline(1)
				    || !DeterministicSimulation.BeginReadyReplayHostOpinionWindow(2))
					return UnitTestResult.Fail(
						"Could not arrange the Ready replay discontinuity check");
				DeterministicSimulation.ObserveHostOpinion(
					new DeterministicSyncOpinion(
						baselineTick + 1, 0, 1,
						DeterministicSimulation.ProtocolSimulationDeltaTime));
				DeterministicSimulation.ObserveHostOpinion(
					new DeterministicSyncOpinion(
						baselineTick + 3, 0, 3,
						DeterministicSimulation.ProtocolSimulationDeltaTime));
				return DeterministicSimulation.IsDesynced
				       && DeterministicSimulation.DesyncReason.Contains(
					       "non-contiguous Ready replay host opinion")
					? UnitTestResult.Pass(
						"Committed replay accepts bounded contiguous opinions and rejects a gap")
					: UnitTestResult.Fail(
						"Ready replay admitted a gap or failed to accept its committed contiguous range");
			}
			finally
			{
				DeterministicSimulation.Reset();
				MultiplayerSession.SetTransportHost(originalHost);
				MultiplayerSession.InSession = originalSession;
			}
		}

		private static bool RejectsWire(
			DeterministicCommandPacket packet, Action<BinaryWriter> write)
		{
			try
			{
				using var stream = new MemoryStream();
				using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
					write(writer);
				stream.Position = 0;
				using var reader = new BinaryReader(stream, Encoding.UTF8, true);
				packet.Deserialize(reader);
				return false;
			}
			catch (InvalidDataException)
			{
				return true;
			}
		}

		private static int PatchUnityRandomCalls(Harmony harmony)
		{
			var transpiler = new HarmonyMethod(
				AccessTools.Method(typeof(DeterministicSyncBoundaryTests), nameof(ReplaceUnityRandomCalls)));
			MethodInfo[] boundaries = AccessTools
				.GetDeclaredMethods(typeof(DeterministicSimulation))
				.Where(method => ReflectionExecutionGraph
					.ReadInstructions(method)
					.Any(instruction =>
						instruction.Operand is MethodInfo called
						&& called.DeclaringType == typeof(UnityEngine.Random)))
				.ToArray();
			foreach (MethodInfo boundary in boundaries)
				harmony.Patch(boundary, transpiler: transpiler);
			return boundaries.Length;
		}

		private static IEnumerable<CodeInstruction> ReplaceUnityRandomCalls(
			IEnumerable<CodeInstruction> instructions)
		{
			foreach (CodeInstruction instruction in instructions)
			{
				if (instruction.operand is MethodInfo method
				    && method.DeclaringType == typeof(UnityEngine.Random))
					instruction.operand = AccessTools.Method(
						typeof(DeterministicSyncBoundaryTests), $"Shim{method.Name}");
				yield return instruction;
			}
		}

		private static UnityEngine.Random.State Shimget_state() => _shimRandomState;
		private static void Shimset_state(UnityEngine.Random.State state) => _shimRandomState = state;
		private static void ShimInitState(int seed) => _shimRandomState = CreateRandomState(seed);

		private static UnityEngine.Random.State CreateRandomState(int seed)
		{
			byte[] bytes = new byte[Marshal.SizeOf<UnityEngine.Random.State>()];
			for (int index = 0; index < bytes.Length; index++)
				bytes[index] = (byte)(seed >> ((index & 3) * 8));
			IntPtr buffer = Marshal.AllocHGlobal(bytes.Length);
			try
			{
				Marshal.Copy(bytes, 0, buffer, bytes.Length);
				return Marshal.PtrToStructure<UnityEngine.Random.State>(buffer);
			}
			finally
			{
				Marshal.FreeHGlobal(buffer);
			}
		}

		private static bool SameUnityRandomState(
			UnityEngine.Random.State expected,
			UnityEngine.Random.State actual)
		{
			byte[] expectedBytes = RandomStateBytes(expected);
			byte[] actualBytes = RandomStateBytes(actual);
			if (expectedBytes.Length != actualBytes.Length)
				return false;
			for (int index = 0; index < expectedBytes.Length; index++)
				if (expectedBytes[index] != actualBytes[index])
					return false;
			return true;
		}

		private static byte[] RandomStateBytes(UnityEngine.Random.State state)
		{
			int size = Marshal.SizeOf<UnityEngine.Random.State>();
			IntPtr buffer = Marshal.AllocHGlobal(size);
			try
			{
				Marshal.StructureToPtr(state, buffer, false);
				var bytes = new byte[size];
				Marshal.Copy(buffer, bytes, 0, size);
				return bytes;
			}
			finally
			{
				Marshal.FreeHGlobal(buffer);
			}
		}

		private static void WriteCommandWire(
			BinaryWriter writer, long tick, ulong sequence,
			ulong senderId, int packetId, int payloadLength, bool writeControlOnly = true)
		{
			writer.Write(tick);
			writer.Write(sequence);
			writer.Write(senderId);
			writer.Write(packetId);
			writer.Write(payloadLength);
			if (writeControlOnly)
				writer.Write(false);
		}
	}
}
