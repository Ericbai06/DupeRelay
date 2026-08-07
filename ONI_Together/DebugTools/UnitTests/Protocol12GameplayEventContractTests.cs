using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Patches.DLC.Aquatic;
using ONI_Together.Patches.GamePatches;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12GameplayEventContractTests
	{
		[UnitTest(
			name: "Protocol 12 exposes an explicit tick entry for every audited gameplay event",
			category: "Determinism")]
		public static UnitTestResult AuditedGameplayEventsHaveExplicitEntries()
		{
			// Given
			var sequenceKinds = (Dictionary<string, DeterministicGameplayEventKind>)
				AccessTools.Field(typeof(DeterministicVictorySequencePatch), "Kinds")
					.GetValue(null);
			DeterministicGameplayEventKind[] directKinds =
			{
				DeterministicGameplayEventKind.AutoRocket,
				DeterministicGameplayEventKind.WarpDuplicant,
				DeterministicGameplayEventKind.LargeImpactorRevealCompleted,
				DeterministicGameplayEventKind.Unlock,
				DeterministicGameplayEventKind.GravitasBathroomPopupCompleted,
				DeterministicGameplayEventKind.MinnowPopupCompleted,
				DeterministicGameplayEventKind.FocusTargetCompleted,
				DeterministicGameplayEventKind.MinnowDiscover,
				DeterministicGameplayEventKind.MinnowToggleDelivery,
				DeterministicGameplayEventKind.FocusTargetStarted,
				DeterministicGameplayEventKind.NativeSpawnOre,
				DeterministicGameplayEventKind.IncubationTransition,
			};
			MethodInfo submit = AccessTools.Method(
				typeof(DeterministicGameplayEventPacket), "Submit");
			MethodInfo submitNative = AccessTools.Method(
				typeof(DeterministicGameplayEventPacket), "SubmitNativeSpawnOre");
			MethodInfo enqueueIncubation = AccessTools.Method(
				typeof(DeterministicGameplayEventPacket),
				"EnqueueIncubationTransition");

			// When
			var covered = sequenceKinds.Values.Concat(directKinds).ToHashSet();
			bool complete = Enum.GetValues(typeof(DeterministicGameplayEventKind))
				.Cast<DeterministicGameplayEventKind>()
				.All(covered.Contains);
			bool entriesDelegate = new[]
				{
					typeof(DeterministicAutoRocketPatch),
					typeof(DeterministicVictorySequencePatch),
					typeof(DeterministicWarpPortalPatch),
					typeof(DeterministicFocusTargetStartPatch),
					typeof(DeterministicFocusTargetPatch),
					typeof(MinnowPoiButtonPatch),
					typeof(DeterministicMinnowQuestPopupCallbackPatch)
				}
				.Select(type => AccessTools.Method(type, "Prefix"))
				.All(prefix => ReflectionExecutionGraph.Reaches(prefix, submit));
			bool nativeEntry = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(
					typeof(DeterministicNativeSpawnOreBridge), "SpawnOrSchedule"),
				submitNative);
			bool incubationEntry = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(
					typeof(DeterministicIncubationTransitionPatch), "Prefix"),
				enqueueIncubation);

			// Then
			return complete && covered.Count == 20
			       && (byte)DeterministicGameplayEventKind.NativeSpawnOre == 19
			       && (byte)DeterministicGameplayEventKind
				       .IncubationTransition == 20
			       && entriesDelegate && nativeEntry && incubationEntry
				? UnitTestResult.Pass("All audited gameplay events enter through deterministic commands")
				: UnitTestResult.Fail(
					$"Gameplay event entry coverage drifted: complete={complete}, " +
					$"count={covered.Count}, delegates={entriesDelegate}, "
					+ $"native={nativeEntry},incubation={incubationEntry}");
		}

		[UnitTest(
			name: "Protocol 12 gameplay event packet roundtrips every explicit event kind",
			category: "Determinism")]
		public static UnitTestResult GameplayEventPacketRoundtripsEveryKind()
		{
			// Given
			DeterministicGameplayEventKind[] kinds = Enum
				.GetValues(typeof(DeterministicGameplayEventKind))
				.Cast<DeterministicGameplayEventKind>()
				.ToArray();

			// When
			bool roundtrips = kinds.All(kind => Roundtrips(kind, 41, "protocol-12"));

			// Then
			return roundtrips
				? UnitTestResult.Pass("Every explicit gameplay event kind preserves its wire fields")
				: UnitTestResult.Fail("A gameplay event kind lost its wire identity");
		}

		[UnitTest(
			name: "Protocol 12 admits incubation animation transitions only through authoritative tickets",
			category: "Determinism")]
		public static UnitTestResult IncubationTransitionRoutesEveryPhase()
		{
			bool offline = DeterministicTransitionAdmission.Resolve(
				targetedTransition: true,
				inSession: false,
				deterministicActive: false,
				simulating: false,
				applyingDeterministicCommand: false,
				isHost: false,
				applyingBaseline: false)
				== DeterministicTransitionAdmissionDisposition.RunOriginal;
			bool unrelated = DeterministicTransitionAdmission.Resolve(
				targetedTransition: false,
				inSession: true,
				deterministicActive: true,
				simulating: false,
				applyingDeterministicCommand: false,
				isHost: true,
				applyingBaseline: false)
				== DeterministicTransitionAdmissionDisposition.RunOriginal;
			bool loading = DeterministicTransitionAdmission.Resolve(
				targetedTransition: true,
				inSession: true,
				deterministicActive: false,
				simulating: false,
				applyingDeterministicCommand: false,
				isHost: true,
				applyingBaseline: false)
				== DeterministicTransitionAdmissionDisposition.RunOriginal;
			bool hostPresentation = DeterministicTransitionAdmission.Resolve(
				targetedTransition: true,
				inSession: true,
				deterministicActive: true,
				simulating: false,
				applyingDeterministicCommand: false,
				isHost: true,
				applyingBaseline: false)
				== DeterministicTransitionAdmissionDisposition.QueueAuthoritative;
			bool hostNativeIngress = DeterministicTransitionAdmission.Resolve(
				targetedTransition: true,
				inSession: true,
				deterministicActive: true,
				simulating: true,
				applyingDeterministicCommand: false,
				isHost: true,
				applyingBaseline: false)
				== DeterministicTransitionAdmissionDisposition.QueueAuthoritative;
			bool client = DeterministicTransitionAdmission.Resolve(
				targetedTransition: true,
				inSession: true,
				deterministicActive: true,
				simulating: false,
				applyingDeterministicCommand: false,
				isHost: false,
				applyingBaseline: false)
				== DeterministicTransitionAdmissionDisposition.SuppressLocal;
			bool baseline = DeterministicTransitionAdmission.Resolve(
				targetedTransition: true,
				inSession: true,
				deterministicActive: true,
				simulating: false,
				applyingDeterministicCommand: false,
				isHost: true,
				applyingBaseline: true)
				== DeterministicTransitionAdmissionDisposition.SuppressLocal;
			return offline && unrelated && loading && hostPresentation
			       && hostNativeIngress && client && baseline
				? UnitTestResult.Pass(
					"Host ingress queues authoritative tickets, clients/baseline suppress, and only deterministic command replay runs the native transition")
				: UnitTestResult.Fail(
					$"Incubation transition routing drifted: offline={offline},"
					+ $"unrelated={unrelated},loading={loading},"
					+ $"hostPresentation={hostPresentation},"
					+ $"hostIngress={hostNativeIngress},"
					+ $"client={client},baseline={baseline}");
		}

		[UnitTest(
			name: "Protocol 12 distinguishes incubation client ingress from canonical replay",
			category: "Determinism")]
		public static UnitTestResult
			IncubationTransitionDistinguishesLocalIngressFromCanonicalReplay()
		{
			bool hostNativeIngress =
				DeterministicTransitionAdmission.Resolve(
					targetedTransition: true,
					inSession: true,
					deterministicActive: true,
					simulating: true,
					applyingDeterministicCommand: false,
					isHost: true,
					applyingBaseline: false)
				== DeterministicTransitionAdmissionDisposition.QueueAuthoritative;
			bool localClientIngress =
				DeterministicTransitionAdmission.Resolve(
					targetedTransition: true,
					inSession: true,
					deterministicActive: true,
					simulating: true,
					applyingDeterministicCommand: false,
					isHost: false,
					applyingBaseline: false)
				== DeterministicTransitionAdmissionDisposition.SuppressLocal;
			bool canonicalReplay;
			bool baselineReplay;
			using (DeterministicCommandContext.Enter(senderId: 17))
			{
				bool applyingDeterministicCommand =
					DeterministicCommandContext.IsApplying;
				canonicalReplay = applyingDeterministicCommand
					&& DeterministicTransitionAdmission.Resolve(
						targetedTransition: true,
						inSession: true,
						deterministicActive: true,
						simulating: true,
						applyingDeterministicCommand:
						applyingDeterministicCommand,
						isHost: false,
						applyingBaseline: false)
					== DeterministicTransitionAdmissionDisposition.RunOriginal;
				baselineReplay = applyingDeterministicCommand
					&& DeterministicTransitionAdmission.Resolve(
						targetedTransition: true,
						inSession: true,
						deterministicActive: true,
						simulating: true,
						applyingDeterministicCommand:
						applyingDeterministicCommand,
						isHost: false,
						applyingBaseline: true)
					== DeterministicTransitionAdmissionDisposition.SuppressLocal;
			}

			return hostNativeIngress && localClientIngress
			       && canonicalReplay && baselineReplay
				? UnitTestResult.Pass(
					"Native host ingress queues, client ingress stays suppressed, authenticated canonical replay runs the native transition, and baseline replay remains fenced")
				: UnitTestResult.Fail(
					$"Incubation replay admission drifted: host={hostNativeIngress},"
					+ $"local={localClientIngress},"
					+ $"canonical={canonicalReplay},baseline={baselineReplay}");
		}

		[UnitTest(
			name: "Protocol 12 incubation ticket wire and Native transition target are exact",
			category: "Determinism")]
		public static UnitTestResult IncubationTicketAndTargetAreExact()
		{
			bool bounds =
				DeterministicGameplayEventPacket.IsValidIncubationTransition(
					DeterministicGameplayEventKind.IncubationTransition,
					eggNetId: 7,
					text: string.Empty,
					lifecycleRevision: 11,
					spawnedPrefabHash: 13,
					DeterministicIncubationTransitionPhase.Start)
				&& !DeterministicGameplayEventPacket
					.IsValidIncubationTransition(
						DeterministicGameplayEventKind
							.IncubationTransition,
						eggNetId: 0,
						text: string.Empty,
						lifecycleRevision: 11,
						spawnedPrefabHash: 13,
						DeterministicIncubationTransitionPhase.Start)
				&& !DeterministicGameplayEventPacket
					.IsValidIncubationTransition(
						DeterministicGameplayEventKind
							.IncubationTransition,
						eggNetId: 7,
						text: "smuggled",
						lifecycleRevision: 11,
						spawnedPrefabHash: 13,
						DeterministicIncubationTransitionPhase.Start)
				&& !DeterministicGameplayEventPacket
					.IsValidIncubationTransition(
						DeterministicGameplayEventKind
							.IncubationTransition,
						eggNetId: 7,
						text: string.Empty,
						lifecycleRevision: 0,
						spawnedPrefabHash: 13,
						(DeterministicIncubationTransitionPhase)99);
			MethodBase target = (MethodBase)AccessTools.Method(
					typeof(DeterministicIncubationTransitionPatch),
					"TargetMethod")
				.Invoke(null, null);
			bool exactTarget =
				target?.Name == nameof(StateMachine.Instance.GoTo)
				&& target.GetParameters().Length == 1
				&& target.GetParameters()[0].ParameterType
				== typeof(StateMachine.BaseState);
			MethodInfo spawnBaby = AccessTools.DeclaredMethod(
				typeof(IncubationMonitor),
				"SpawnBaby",
				new[] { typeof(IncubationMonitor.Instance) });
			MethodInfo instantiate = AccessTools.Method(
				typeof(Util),
				nameof(Util.KInstantiate),
				new[] { typeof(GameObject), typeof(Vector3) });
			MethodInfo setActive = AccessTools.Method(
				typeof(GameObject),
				nameof(GameObject.SetActive),
				new[] { typeof(bool) });
			MethodInfo unregister = AccessTools.DeclaredMethod(
				typeof(SaveManager),
				nameof(SaveManager.Unregister),
				new[] { typeof(SaveLoadRoot) });
			MethodInfo finalCleanup = AccessTools.DeclaredMethod(
				typeof(SaveLoadRoot), "OnCleanUp", Type.EmptyTypes);
			bool exactLifecycle =
				spawnBaby != null
				&& instantiate != null
				&& setActive != null
				&& unregister != null
				&& finalCleanup != null
				&& ReflectionExecutionGraph.Reaches(
					spawnBaby, instantiate)
				&& ReflectionExecutionGraph.Reaches(
					spawnBaby, setActive)
				&& ReflectionExecutionGraph.Reaches(
					finalCleanup, unregister);
			bool membershipRewrite = false;
			bool rewriteFailsClosed = false;
			if (spawnBaby != null)
			{
				CodeInstruction[] input =
					PatchProcessor.GetOriginalInstructions(spawnBaby).ToArray();
				IReadOnlyList<CodeInstruction> output =
					DeterministicIncubationSaveMembershipPatch
						.RewriteSpawnBabySaveMembership(input);
				membershipRewrite =
					DeterministicIncubationSaveMembershipPatch
						.ContainsEarlySaveUnregisterChain(input)
					&& !DeterministicIncubationSaveMembershipPatch
						.ContainsEarlySaveUnregisterChain(output)
					&& output.Count == input.Length - 5;
			}
			try
			{
				DeterministicIncubationSaveMembershipPatch
					.RewriteSpawnBabySaveMembership(
						Array.Empty<CodeInstruction>());
			}
			catch (InvalidProgramException)
			{
				rewriteFailsClosed = true;
			}
			return bounds && exactTarget && exactLifecycle
			       && membershipRewrite && rewriteFailsClosed
				? UnitTestResult.Pass(
					"Ticket fields are bounded, the exact Native transition is owned, the egg remains save-registered through hatching_pst, and final cleanup still unregisters it")
				: UnitTestResult.Fail(
					$"Incubation contract drifted: bounds={bounds},"
					+ $"target={exactTarget},lifecycle={exactLifecycle},"
					+ $"membership={membershipRewrite},"
					+ $"failClosed={rewriteFailsClosed}");
		}

		[UnitTest(
			name: "Host-generated incubation tickets deduplicate without blocking other command kinds",
			category: "Determinism")]
		public static UnitTestResult HostGeneratedIncubationTicketsDeduplicate()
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
				DeterministicSimulation.StartHost(17, 0);
				DeterministicGameplayEventPacket incubation =
					DeterministicGameplayEventPacket
						.CreateIncubationTransition(
							eggNetId: 41,
							lifecycleRevision: 73,
							spawnedPrefabHash: 991,
							phase:
							DeterministicIncubationTransitionPhase.Start);
				bool first = DeterministicSimulation
					.EnqueueHostGeneratedCommand(incubation);
				bool duplicate = DeterministicSimulation
					.EnqueueHostGeneratedCommand(incubation);
				bool oneTicket =
					DeterministicSimulation.PendingHostGeneratedCommandCount
					== 1;
				DeterministicGameplayEventPacket ore =
					DeterministicGameplayEventPacket.CreateNativeSpawnOre(
						(int)SimHashes.CarbonDioxide,
						default,
						1f,
						300f,
						0,
						0,
						preventMerge: false,
						forceTemperature: false,
						manualActivation: false);
				bool otherKind = DeterministicSimulation
					.EnqueueHostGeneratedCommand(ore);
				bool twoKinds =
					DeterministicSimulation.PendingHostGeneratedCommandCount
					== 2;
				return first && duplicate && oneTicket
				       && otherKind && twoKinds
					? UnitTestResult.Pass(
						"Repeated egg/lifecycle/phase tickets collapse to one while non-ticket host-generated commands retain independent capacity")
					: UnitTestResult.Fail(
						$"Host-generated ticket dedupe drifted: first={first},"
						+ $"duplicate={duplicate},one={oneTicket},"
						+ $"other={otherKind},two={twoKinds}");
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
			name: "Host-generated incubation ticket ledger survives inbox flush boundaries and rejects payload aliasing",
			category: "Determinism")]
		public static UnitTestResult
			HostGeneratedIncubationTicketLedgerIsFailClosed()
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
				DeterministicSimulation.StartHost(19, 0);
				DeterministicGameplayEventPacket ticket =
					DeterministicGameplayEventPacket
						.CreateIncubationTransition(
							41, 73, 991,
							DeterministicIncubationTransitionPhase.Start);
				bool first = DeterministicSimulation
					.EnqueueHostGeneratedCommand(ticket);
				DeterministicGameplayEventPacket ore =
					DeterministicGameplayEventPacket.CreateNativeSpawnOre(
						(int)SimHashes.CarbonDioxide,
						default,
						1f,
						300f,
						0,
						0,
						preventMerge: false,
						forceTemperature: false,
						manualActivation: false);
				bool filled = true;
				for (int index = 1;
				     index < DeterministicSimulation
					     .MaxPendingHostGeneratedCommands;
				     index++)
					filled &= DeterministicSimulation
						.EnqueueHostGeneratedCommand(ore);
				bool duplicateAtCapacity = DeterministicSimulation
					.EnqueueHostGeneratedCommand(ticket);
				bool newAtCapacity = DeterministicSimulation
					.EnqueueHostGeneratedCommand(
						DeterministicGameplayEventPacket
							.CreateIncubationTransition(
								41, 73, 991,
								DeterministicIncubationTransitionPhase
									.Complete));
				bool exactCapacity =
					DeterministicSimulation.PendingHostGeneratedCommandCount
					== DeterministicSimulation
						.MaxPendingHostGeneratedCommands;

				DeterministicSimulation.Reset();
				Protocol12DeterministicFixture.UseSyntheticRuntime();
				DeterministicSimulation.StartHost(23, 0);
				bool admitted = DeterministicSimulation
					.EnqueueHostGeneratedCommand(ticket);
				bool aliasRejected = !DeterministicSimulation
					.EnqueueHostGeneratedCommand(
						DeterministicGameplayEventPacket
							.CreateIncubationTransition(
								41, 73, 992,
								DeterministicIncubationTransitionPhase.Start));
				bool frozen = DeterministicSimulation.IsDesynced
				              && DeterministicSimulation.DesyncReason.Contains(
					              "different payload",
					              StringComparison.Ordinal);
				return first && filled && duplicateAtCapacity
				       && !newAtCapacity && exactCapacity
				       && admitted && aliasRejected && frozen
					? UnitTestResult.Pass(
						"Exact tickets remain idempotent at capacity while key/payload aliasing freezes the session")
					: UnitTestResult.Fail(
						$"Ticket ledger drifted: first={first},filled={filled},"
						+ $"duplicate={duplicateAtCapacity},"
						+ $"new={newAtCapacity},capacity={exactCapacity},"
						+ $"admitted={admitted},alias={aliasRejected},"
						+ $"frozen={frozen}");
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
			name: "Protocol 12 closes Minnow legacy requests and admits toggle events from clients",
			category: "Determinism")]
		public static UnitTestResult MinnowUsesDeterministicClientEventAdmission()
		{
			// Given
			MethodInfo controls = AccessTools.PropertyGetter(
				typeof(DeterministicSimulation), nameof(DeterministicSimulation.ControlsSimulation));
			MethodInfo submit = AccessTools.Method(
				typeof(DeterministicGameplayEventPacket), "Submit");
			MethodInfo button = AccessTools.Method(typeof(MinnowPoiButtonPatch), "Prefix");
			MethodInfo popup = AccessTools.Method(
				typeof(DeterministicMinnowQuestPopupCallbackPatch), "Prefix");

			// When
			DeterministicGameplayEventPacket toggle =
				Deserialize(DeterministicGameplayEventKind.MinnowToggleDelivery, 9, string.Empty);
			DeterministicGameplayEventPacket discover =
				Deserialize(DeterministicGameplayEventKind.MinnowDiscover, 9, string.Empty);
			bool deterministicBranches = ReflectionExecutionGraph.Reaches(button, controls)
			                             && ReflectionExecutionGraph.Reaches(button, submit)
			                             && ReflectionExecutionGraph.Reaches(popup, controls)
			                             && ReflectionExecutionGraph.Reaches(popup, submit);

			// Then
			return toggle.AllowsClientSubmission && !discover.AllowsClientSubmission
			       && deterministicBranches
				? UnitTestResult.Pass("Minnow deterministic branch uses admitted client events")
				: UnitTestResult.Fail(
					$"Minnow admission drifted: toggle={toggle.AllowsClientSubmission}, " +
					$"discover={discover.AllowsClientSubmission}, branch={deterministicBranches}");
		}

		[UnitTest(
			name: "Protocol 12 routes native spawn-ore callbacks by deterministic phase",
			category: "Determinism")]
		public static UnitTestResult NativeSpawnOreRoutesEveryPhase()
		{
			bool offline = DeterministicNativeSpawnOreBridge.ResolveDisposition(
				inSession: false,
				deterministicActive: false,
				simulating: false,
				isHost: false) == NativeSpawnOreDisposition.RunOriginal;
			bool loadingHost = DeterministicNativeSpawnOreBridge.ResolveDisposition(
				inSession: true,
				deterministicActive: false,
				simulating: false,
				isHost: true) == NativeSpawnOreDisposition.RunOriginal;
			bool activeHost = DeterministicNativeSpawnOreBridge.ResolveDisposition(
				inSession: true,
				deterministicActive: true,
				simulating: true,
				isHost: true) == NativeSpawnOreDisposition.ScheduleAuthoritative;
			bool activeClient = DeterministicNativeSpawnOreBridge.ResolveDisposition(
				inSession: true,
				deterministicActive: true,
				simulating: true,
				isHost: false) == NativeSpawnOreDisposition.SuppressLocal;
			bool escapedTick = DeterministicNativeSpawnOreBridge.ResolveDisposition(
				inSession: true,
				deterministicActive: true,
				simulating: false,
				isHost: true) == NativeSpawnOreDisposition.QueueAuthoritative;
			bool applyingClient = DeterministicNativeSpawnOreBridge.ResolveDisposition(
				inSession: true,
				deterministicActive: true,
				simulating: false,
				isHost: false,
				applyingBaseline: true) == NativeSpawnOreDisposition.SuppressLocal;
			bool directTick = DeterministicNativeSpawnOreBoundaryPatch.ResolveDisposition(
				inSession: true,
				active: true,
				simulating: true,
				applyingBaseline: false,
				materializerNativeCall: false)
				== NativeSpawnOreDirectDisposition.MaterializeDeterministically;
			bool directOutside = DeterministicNativeSpawnOreBoundaryPatch.ResolveDisposition(
				inSession: true,
				active: true,
				simulating: false,
				applyingBaseline: false,
				materializerNativeCall: false)
				== NativeSpawnOreDirectDisposition.RejectOutsideTick;
			bool materializerBypass =
				DeterministicNativeSpawnOreBoundaryPatch.ResolveDisposition(
					inSession: true,
					active: true,
					simulating: true,
					applyingBaseline: false,
					materializerNativeCall: true)
				== NativeSpawnOreDirectDisposition.RunOriginal;

			return offline && loadingHost
			       && activeHost && activeClient && escapedTick
			       && applyingClient && directTick && directOutside
			       && materializerBypass
				? UnitTestResult.Pass(
					"Discarded callbacks schedule or queue on the host, return-consuming tick callbacks materialize synchronously, and recovery/client callbacks cannot mutate local state")
				: UnitTestResult.Fail(
					$"Native spawn-ore phase routing drifted: offline={offline}, "
					+ $"load={loadingHost}, "
					+ $"host={activeHost}, client={activeClient}, queued={escapedTick}, "
					+ $"applying={applyingClient}, directTick={directTick}, "
					+ $"directOutside={directOutside}, bypass={materializerBypass}");
		}

		[UnitTest(
			name: "Protocol 12 rewrites every Native discarded spawn-ore result",
			category: "Determinism")]
		public static UnitTestResult NativeSpawnOreTranspilerIsExact()
		{
			MethodInfo original = AccessTools.Method(
				typeof(Substance),
				nameof(Substance.SpawnResource),
				new[]
				{
					typeof(Vector3), typeof(float), typeof(float), typeof(byte),
					typeof(int), typeof(bool), typeof(bool), typeof(bool),
				});
			MethodInfo replacement = AccessTools.Method(
				typeof(DeterministicNativeSpawnOreBridge), "SpawnOrSchedule");
			MethodInfo transpiler = AccessTools.Method(
				typeof(DeterministicNativeSpawnOrePatch), "Transpiler");
			NativeSpawnOreCallsiteAudit audit =
				DeterministicNativeSpawnOrePatch.AuditCallsites();
			bool exactCatalog =
				audit.TotalCalls
				== DeterministicNativeSpawnOrePatch.ExpectedSpawnResourceCallCount
				&& audit.DiscardedResultCalls
				== DeterministicNativeSpawnOrePatch
					.ExpectedSpawnResourceDiscardedResultCallCount
				&& audit.TargetMethods.Count
				== DeterministicNativeSpawnOrePatch
					.ExpectedSpawnResourceTargetMethodCount
				&& audit.TargetMethods.Contains(
					AccessTools.Method(
						typeof(Game), "StepTheSim", new[] { typeof(float) }));
			bool exactOutput = true;
			foreach (MethodBase target in audit.TargetMethods)
			{
				CodeInstruction[] input =
					PatchProcessor.GetOriginalInstructions(target).ToArray();
				CodeInstruction[] output = InvokeTranspiler(
					transpiler, input, target);
				int discardedInput = Enumerable.Range(0, input.Length)
					.Count(index =>
						input[index].Calls(original)
						&& index + 1 < input.Length
						&& input[index + 1].opcode == OpCodes.Pop);
				int remainingDiscarded = Enumerable.Range(0, output.Length)
					.Count(index =>
						output[index].Calls(original)
						&& index + 1 < output.Length
						&& output[index + 1].opcode == OpCodes.Pop);
				int replacements =
					output.Count(instruction => instruction.Calls(replacement));
				exactOutput &= discardedInput > 0
				               && remainingDiscarded == 0
				               && replacements == discardedInput;
			}
			bool failsFast;
			try
			{
				InvokeTranspiler(
					transpiler,
					Array.Empty<CodeInstruction>(),
					audit.TargetMethods.First());
				failsFast = false;
			}
			catch (TargetInvocationException exception)
			{
				failsFast = exception.InnerException is InvalidOperationException;
			}
			catch (InvalidOperationException)
			{
				failsFast = true;
			}

			return exactCatalog && exactOutput && failsFast
				? UnitTestResult.Pass(
					"The exact Native catalog contains 42 calls, rewrites all 20 discarded results across 20 methods, preserves return consumers, and fails fast on IL drift")
				: UnitTestResult.Fail(
					$"Native spawn-ore rewrite drifted: total={audit.TotalCalls}, "
					+ $"discarded={audit.DiscardedResultCalls}, "
					+ $"methods={audit.TargetMethods.Count}, catalog={exactCatalog}, "
					+ $"output={exactOutput}, failFast={failsFast}");
		}

		[UnitTest(
			name: "Protocol 12 preserves native spawn-ore commands through baseline capture",
			category: "Determinism")]
		public static UnitTestResult NativeSpawnOreCommandOwnsLifecycleAndBaseline()
		{
			MethodInfo submit = AccessTools.Method(
				typeof(DeterministicGameplayEventPacket), "SubmitNativeSpawnOre");
			MethodInfo generated = AccessTools.Method(
				typeof(DeterministicSimulation), "ScheduleHostGeneratedCommand");
			MethodInfo enqueue = AccessTools.Method(
				typeof(DeterministicSimulation), "EnqueueHostGeneratedCommand");
			MethodInfo flush = AccessTools.Method(
				typeof(DeterministicSimulation), "FlushHostGeneratedCommandInbox");
			MethodInfo schedule = AccessTools.Method(
				typeof(DeterministicCommandTimeline), "ScheduleHost");
			MethodInfo capture = AccessTools.Method(
				typeof(DeterministicSimulation), "CaptureBaseline");
			MethodInfo capturePending = AccessTools.Method(
				typeof(DeterministicCommandTimeline), "CapturePending");
			MethodInfo run = AccessTools.Method(
				typeof(DeterministicGameplayEventPacket), "RunNativeSpawnOre");
			MethodInfo materialize = AccessTools.Method(
				typeof(DeterministicNativeSpawnOreMaterializer), "Materialize");
			MethodInfo spawn = AccessTools.Method(
				typeof(Substance),
				nameof(Substance.SpawnResource),
				new[]
				{
					typeof(Vector3), typeof(float), typeof(float), typeof(byte),
					typeof(int), typeof(bool), typeof(bool), typeof(bool),
					});
			MethodInfo registerIdentity = AccessTools.Method(
				typeof(NetworkIdentity),
				nameof(NetworkIdentity.RegisterIdentity));
			MethodInfo instantiatePostfix = AccessTools.Method(
				typeof(DeterministicPrefabInstantiationPatch), "Postfix");
			MethodInfo recordInstantiation = AccessTools.Method(
				typeof(NetworkIdentityRegistrationDiagnostics),
				nameof(NetworkIdentityRegistrationDiagnostics.RecordInstantiation));
			MethodInfo describeOrigin = AccessTools.Method(
				typeof(NetworkIdentityRegistrationDiagnostics),
				nameof(NetworkIdentityRegistrationDiagnostics.DescribeOrigin));
			bool commandPath = ReflectionExecutionGraph.Reaches(submit, generated)
			                   && ReflectionExecutionGraph.Reaches(submit, enqueue)
			                   && ReflectionExecutionGraph.Reaches(generated, schedule)
			                   && ReflectionExecutionGraph.Reaches(flush, schedule);
			bool baselinePath =
				ReflectionExecutionGraph.Reaches(capture, flush)
				&& ReflectionExecutionGraph.Reaches(capture, capturePending);
			bool materializationPath =
				ReflectionExecutionGraph.Reaches(run, materialize)
				&& ReflectionExecutionGraph.Reaches(materialize, spawn);
			MethodBase[] instantiateTargets =
				DeterministicPrefabInstantiationPatch.TargetMethods().ToArray();
			bool prefabInstantiationBoundary =
				instantiateTargets.Length
				== DeterministicPrefabInstantiationPatch
					.ExpectedGameObjectOverloadCount
				&& instantiateTargets.All(method =>
					method.Name == nameof(Util.KInstantiate)
					&& ((MethodInfo)method).ReturnType == typeof(GameObject))
				&& ReflectionExecutionGraph.Reaches(
					instantiatePostfix, registerIdentity)
				&& ReflectionExecutionGraph.Reaches(
					instantiatePostfix, recordInstantiation)
				&& ReflectionExecutionGraph.Reaches(
					registerIdentity, describeOrigin);
			bool generatedAdmission =
				DeterministicSimulation.CanScheduleHostGeneratedCommand(
					desynced: false,
					active: true,
					isHost: true,
					gameplayCommand: true,
					validHost: true,
					simulating: true)
				&& !DeterministicSimulation.CanScheduleHostGeneratedCommand(
					desynced: true,
					active: true,
					isHost: true,
					gameplayCommand: true,
					validHost: true,
					simulating: true)
				&& !DeterministicSimulation.CanScheduleHostGeneratedCommand(
					desynced: false,
					active: true,
					isHost: false,
					gameplayCommand: true,
					validHost: true,
					simulating: true)
				&& !DeterministicSimulation.CanScheduleHostGeneratedCommand(
					desynced: false,
					active: true,
					isHost: true,
					gameplayCommand: true,
					validHost: true,
					simulating: false);
			bool queuedAdmission =
				DeterministicSimulation.CanEnqueueHostGeneratedCommand(
					desynced: false,
					active: true,
					isHost: true,
					gameplayCommand: true,
					validHost: true,
					simulating: false,
					pendingCount: 0,
					capacity: 256)
				&& !DeterministicSimulation.CanEnqueueHostGeneratedCommand(
					desynced: false,
					active: true,
					isHost: true,
					gameplayCommand: true,
					validHost: true,
					simulating: true,
					pendingCount: 0,
					capacity: 256)
				&& !DeterministicSimulation.CanEnqueueHostGeneratedCommand(
					desynced: false,
					active: true,
					isHost: true,
					gameplayCommand: true,
					validHost: true,
					simulating: false,
					pendingCount: 256,
					capacity: 256);

			return commandPath && baselinePath && materializationPath
			       && prefabInstantiationBoundary
			       && generatedAdmission && queuedAdmission
				? UnitTestResult.Pass(
					"Host-generated ore events schedule in-tick or enter a bounded producer inbox, flush into baseline-owned timeline state, and materialize inside a deterministic tick")
				: UnitTestResult.Fail(
					$"Native spawn-ore lifecycle path drifted: command={commandPath}, "
					+ $"baseline={baselinePath}, materialize={materializationPath}, "
					+ $"prefabBoundary={prefabInstantiationBoundary}, "
					+ $"admission={generatedAdmission}, queued={queuedAdmission}");
		}

		[UnitTest(
			name: "Protocol 12 native ore merge selection is independent of object-layer order",
			category: "Determinism")]
		public static UnitTestResult NativeSpawnOreMergeSelectionIsStable()
		{
			const int elementHash = (int)SimHashes.Algae;
			var high = new NativeSpawnOreCandidateDescriptor(
				traversalIndex: 0,
				netId: 901,
				prefabHash: elementHash,
				hasPrimaryElement: true,
				mass: 2f,
				registered: true,
				lifecycleRevision: 41,
				tombstoned: false);
			var low = new NativeSpawnOreCandidateDescriptor(
				traversalIndex: 1,
				netId: 700,
				prefabHash: elementHash,
				hasPrimaryElement: true,
				mass: 3f,
				registered: true,
				lifecycleRevision: 42,
				tombstoned: false);
			NativeSpawnOreSelection forward =
				DeterministicNativeSpawnOreMaterializer.Select(
					new[] { high, low },
					elementHash,
					incomingMass: 1f,
					preventMerge: false);
			var reversedLow = new NativeSpawnOreCandidateDescriptor(
				traversalIndex: 0,
				netId: low.NetId,
				prefabHash: low.PrefabHash,
				hasPrimaryElement: low.HasPrimaryElement,
				mass: low.Mass,
				registered: low.Registered,
				lifecycleRevision: low.LifecycleRevision,
				tombstoned: low.Tombstoned);
			var reversedHigh = new NativeSpawnOreCandidateDescriptor(
				traversalIndex: 1,
				netId: high.NetId,
				prefabHash: high.PrefabHash,
				hasPrimaryElement: high.HasPrimaryElement,
				mass: high.Mass,
				registered: high.Registered,
				lifecycleRevision: high.LifecycleRevision,
				tombstoned: high.Tombstoned);
			NativeSpawnOreSelection reverse =
				DeterministicNativeSpawnOreMaterializer.Select(
					new[] { reversedLow, reversedHigh },
					elementHash,
					incomingMass: 1f,
					preventMerge: false);
			var invalid = new NativeSpawnOreCandidateDescriptor(
				traversalIndex: 2,
				netId: 0,
				prefabHash: elementHash,
				hasPrimaryElement: true,
				mass: 1f,
				registered: false,
				lifecycleRevision: 0,
				tombstoned: false);
			NativeSpawnOreSelection rejectsInvalid =
				DeterministicNativeSpawnOreMaterializer.Select(
					new[] { high, invalid },
					elementHash,
					incomingMass: 1f,
					preventMerge: false);
			NativeSpawnOreSelection forcedCreate =
				DeterministicNativeSpawnOreMaterializer.Select(
					new[] { high, low },
					elementHash,
					incomingMass: 1f,
					preventMerge: true);

			bool stable = forward.Kind == NativeSpawnOreMaterializationKind.Merge
			              && reverse.Kind == NativeSpawnOreMaterializationKind.Merge
			              && forward.NetId == 700
			              && reverse.NetId == 700;
			bool guarded =
				rejectsInvalid.Kind == NativeSpawnOreMaterializationKind.Invalid
				&& rejectsInvalid.Error.Contains("missing_net_id")
				&& forcedCreate.Kind == NativeSpawnOreMaterializationKind.Create;
			return stable && guarded
				? UnitTestResult.Pass(
					"Merge targets use stable NetId order and invalid lifecycle candidates fail closed")
				: UnitTestResult.Fail(
					$"Native merge policy drifted: stable={stable}, guarded={guarded}, "
					+ $"forward={forward.Kind}/{forward.NetId}, "
					+ $"reverse={reverse.Kind}/{reverse.NetId}, "
					+ $"invalid={rejectsInvalid.Kind}/{rejectsInvalid.Error}");
		}

		[UnitTest(
			name: "Protocol 12 native ore materialization owns an exact allocator transition",
			category: "Determinism")]
		public static UnitTestResult NativeSpawnOreAllocatorTransitionIsExact()
		{
			bool merge =
				DeterministicNativeSpawnOreMaterializer.IsValidAllocatorTransition(
					NativeSpawnOreMaterializationKind.Merge,
					beforeNextNetId: 814,
					beforeLifecycleRevision: 4559,
					afterNextNetId: 814,
					afterLifecycleRevision: 4559,
					selectedNetId: 700,
					resultNetId: 700,
					resultLifecycleRevision: 42);
			bool create =
				DeterministicNativeSpawnOreMaterializer.IsValidAllocatorTransition(
					NativeSpawnOreMaterializationKind.Create,
					beforeNextNetId: 814,
					beforeLifecycleRevision: 4559,
					afterNextNetId: 815,
					afterLifecycleRevision: 4560,
					selectedNetId: 0,
					resultNetId: 814,
					resultLifecycleRevision: 4560);
			bool rejectsMissingClientRevision =
				!DeterministicNativeSpawnOreMaterializer.IsValidAllocatorTransition(
					NativeSpawnOreMaterializationKind.Create,
					beforeNextNetId: 814,
					beforeLifecycleRevision: 4559,
					afterNextNetId: 815,
					afterLifecycleRevision: 4559,
					selectedNetId: 0,
					resultNetId: 814,
					resultLifecycleRevision: 0);
			bool rejectsHiddenAllocation =
				!DeterministicNativeSpawnOreMaterializer.IsValidAllocatorTransition(
					NativeSpawnOreMaterializationKind.Create,
					beforeNextNetId: 814,
					beforeLifecycleRevision: 4559,
					afterNextNetId: 816,
					afterLifecycleRevision: 4560,
					selectedNetId: 0,
					resultNetId: 814,
					resultLifecycleRevision: 4560);

			return merge && create && rejectsMissingClientRevision
			       && rejectsHiddenAllocation
				? UnitTestResult.Pass(
					"Merge preserves allocators while creation advances NetId and lifecycle exactly once")
				: UnitTestResult.Fail(
					$"Native allocator policy drifted: merge={merge}, create={create}, "
					+ $"missingRevision={rejectsMissingClientRevision}, "
					+ $"hiddenAllocation={rejectsHiddenAllocation}");
		}

		[UnitTest(
			name: "Protocol 12 bounds native spawn-ore wire state",
			category: "Determinism")]
		public static UnitTestResult NativeSpawnOreWireStateIsBounded()
		{
			bool valid = DeterministicGameplayEventPacket.IsValidNativeSpawnOre(
				DeterministicGameplayEventKind.NativeSpawnOre,
				targetNetId: 0,
				text: string.Empty,
				elementHash: (int)SimHashes.CarbonDioxide,
				position: new Vector3(10.5f, 20.5f, -23.5f),
				mass: 1f,
				temperature: 300f,
				diseaseCount: 0);
			bool rejectsTarget = !DeterministicGameplayEventPacket.IsValidNativeSpawnOre(
				DeterministicGameplayEventKind.NativeSpawnOre,
				targetNetId: 1,
				text: string.Empty,
				elementHash: (int)SimHashes.CarbonDioxide,
				position: default,
				mass: 1f,
				temperature: 300f,
				diseaseCount: 0);
			bool rejectsPosition = !DeterministicGameplayEventPacket.IsValidNativeSpawnOre(
				DeterministicGameplayEventKind.NativeSpawnOre,
				targetNetId: 0,
				text: string.Empty,
				elementHash: (int)SimHashes.CarbonDioxide,
				position: new Vector3(float.NaN, 0f, 0f),
				mass: 1f,
				temperature: 300f,
				diseaseCount: 0);
			bool rejectsElement = !DeterministicGameplayEventPacket.IsValidNativeSpawnOre(
				DeterministicGameplayEventKind.NativeSpawnOre,
				targetNetId: 0,
				text: string.Empty,
				elementHash: 0,
				position: default,
				mass: 1f,
				temperature: 300f,
				diseaseCount: 0);
			bool rejectsMass = !DeterministicGameplayEventPacket.IsValidNativeSpawnOre(
				DeterministicGameplayEventKind.NativeSpawnOre,
				targetNetId: 0,
				text: string.Empty,
				elementHash: (int)SimHashes.CarbonDioxide,
				position: default,
				mass: 0f,
				temperature: 300f,
				diseaseCount: 0);

			return valid && rejectsTarget && rejectsPosition
			       && rejectsElement && rejectsMass
				? UnitTestResult.Pass(
					"Native ore commands reject identity smuggling, invalid elements, non-finite positions, and depleted element state")
				: UnitTestResult.Fail(
					$"Native spawn-ore bounds drifted: valid={valid}, "
					+ $"target={rejectsTarget}, position={rejectsPosition}, "
					+ $"element={rejectsElement}, mass={rejectsMass}");
		}

		private static bool Roundtrips(
			DeterministicGameplayEventKind kind, int targetNetId, string text)
		{
			if (kind == DeterministicGameplayEventKind.NativeSpawnOre)
				return NativeSpawnOreRoundtrips();
			if (kind
			    == DeterministicGameplayEventKind.IncubationTransition)
				return IncubationTransitionRoundtrips();
			DeterministicGameplayEventPacket output = Deserialize(kind, targetNetId, text);
			return output.Kind == kind && output.TargetNetId == targetNetId
			       && output.Text == text;
		}

		private static bool NativeSpawnOreRoundtrips()
		{
			DeterministicGameplayEventPacket input =
				DeterministicGameplayEventPacket.CreateNativeSpawnOre(
					(int)SimHashes.ContaminatedOxygen,
					new Vector3(89.5f, 276.5f, -23.5f),
					2.5f,
					311.25f,
					3,
					1700,
					preventMerge: true,
					forceTemperature: true,
					manualActivation: false);
			var output = new DeterministicGameplayEventPacket();
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream, System.Text.Encoding.UTF8, true))
				input.Serialize(writer);
			stream.Position = 0;
			using (var reader = new BinaryReader(
				       stream, System.Text.Encoding.UTF8, true))
				output.Deserialize(reader);
			return stream.Position == stream.Length
			       && output.Kind == DeterministicGameplayEventKind.NativeSpawnOre
			       && output.TargetNetId == 0
			       && output.Text == string.Empty
			       && output.NativeElementHash == (int)SimHashes.ContaminatedOxygen
			       && output.NativePosition == new Vector3(89.5f, 276.5f, -23.5f)
			       && output.NativeMass == 2.5f
			       && output.NativeTemperature == 311.25f
			       && output.NativeDiseaseIndex == 3
			       && output.NativeDiseaseCount == 1700
			       && output.NativePreventMerge
			       && output.NativeForceTemperature
			       && !output.NativeManualActivation;
		}

		private static bool IncubationTransitionRoundtrips()
		{
			DeterministicGameplayEventPacket input =
				DeterministicGameplayEventPacket
					.CreateIncubationTransition(
						eggNetId: 41,
						lifecycleRevision: 73,
						spawnedPrefabHash: 991,
						phase:
						DeterministicIncubationTransitionPhase.Complete);
			var output = new DeterministicGameplayEventPacket();
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(
				       stream, System.Text.Encoding.UTF8, true))
				input.Serialize(writer);
			stream.Position = 0;
			using (var reader = new BinaryReader(
				       stream, System.Text.Encoding.UTF8, true))
				output.Deserialize(reader);
			return stream.Position == stream.Length
			       && output.Kind
			       == DeterministicGameplayEventKind.IncubationTransition
			       && output.TargetNetId == 41
			       && output.Text == string.Empty
			       && output.IncubationLifecycleRevision == 73
			       && output.IncubationSpawnedPrefabHash == 991
			       && output.IncubationTransitionPhase
			       == DeterministicIncubationTransitionPhase.Complete;
		}

		private static CodeInstruction[] InvokeTranspiler(
			MethodInfo transpiler,
			IEnumerable<CodeInstruction> input,
			MethodBase target)
			=> ((IEnumerable<CodeInstruction>)transpiler.Invoke(
				null, new object[] { input, target })).ToArray();

		private static DeterministicGameplayEventPacket Deserialize(
			DeterministicGameplayEventKind kind, int targetNetId, string text)
		{
			var output = new DeterministicGameplayEventPacket();
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(
					       stream, System.Text.Encoding.UTF8, true))
				{
					writer.Write((byte)kind);
					writer.Write(targetNetId);
					writer.Write(text);
				}
				stream.Position = 0;
				using var reader = new BinaryReader(stream);
				output.Deserialize(reader);
			}
			return output;
		}

	}
}
