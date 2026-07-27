using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Patches.DLC.Aquatic;
using ONI_Together.Patches.GamePatches;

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
				DeterministicGameplayEventKind.FocusTargetStarted
			};
			MethodInfo submit = AccessTools.Method(
				typeof(DeterministicGameplayEventPacket), "Submit");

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

			// Then
			return complete && covered.Count == 18
			       && (byte)DeterministicGameplayEventKind.FocusTargetStarted == 18
			       && entriesDelegate
				? UnitTestResult.Pass("All audited gameplay events enter through deterministic commands")
				: UnitTestResult.Fail(
					$"Gameplay event entry coverage drifted: complete={complete}, " +
					$"count={covered.Count}, delegates={entriesDelegate}");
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

		private static bool Roundtrips(
			DeterministicGameplayEventKind kind, int targetNetId, string text)
		{
			DeterministicGameplayEventPacket output = Deserialize(kind, targetNetId, text);
			return output.Kind == kind && output.TargetNetId == targetNetId
			       && output.Text == text;
		}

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
