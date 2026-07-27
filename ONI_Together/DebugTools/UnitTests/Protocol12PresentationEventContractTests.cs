using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.Packets.Core;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12PresentationEventContractTests
	{
		private const byte LoadFieldOpcode = 0x7b;
		private const byte LoadStaticFieldOpcode = 0x7e;
		private const int TokenInstructionSize = 5;

		[UnitTest(
			name: "Protocol 12 admits only approved FocusTarget start and completion callbacks",
			category: "Determinism")]
		public static UnitTestResult FocusTargetCallbackWhitelistIsExact()
		{
			Type[] approved = ApprovedFocusTypes();
			bool acceptsKnown = approved.All(type =>
				DeterministicGameplayEventPacket.IsApprovedFocusCallback(type, out string method)
				&& !string.IsNullOrEmpty(method));
			bool rejectsUnknown =
				!DeterministicGameplayEventPacket.IsApprovedFocusCallback(typeof(object), out _)
				&& !DeterministicGameplayEventPacket.IsApprovedFocusCallback(null, out _);
			bool acceptsStarts = approved.All(type =>
				DeterministicGameplayEventPacket.IsApprovedFocusStart(type, out string method)
				&& !string.IsNullOrEmpty(method));
			bool rejectsUnknownStart =
				!DeterministicGameplayEventPacket.IsApprovedFocusStart(typeof(object), out _)
				&& !DeterministicGameplayEventPacket.IsApprovedFocusStart(null, out _);
			MethodInfo startPrefix = AccessTools.Method(
				typeof(DeterministicFocusTargetStartPatch), "Prefix");
			bool patchesAdmit = FocusPatchesUseAdmission(startPrefix);
			bool exactStarts = FocusStartTargetsAreExact();
			DeterministicGameplayEventPacket started = Deserialize(
				DeterministicGameplayEventKind.FocusTargetStarted, 22,
				typeof(MegaBrainTank.StatesInstance).FullName);

			return acceptsKnown && rejectsUnknown && acceptsStarts
			       && rejectsUnknownStart && patchesAdmit && exactStarts
			       && !started.AllowsClientSubmission
				? UnitTestResult.Pass("FocusTarget start and completion admission are whitelist-gated")
				: UnitTestResult.Fail(
					$"FocusTarget whitelist drifted: known={acceptsKnown}, " +
					$"unknown={rejectsUnknown}, starts={acceptsStarts}, " +
					$"startUnknown={rejectsUnknownStart}, " +
					$"patches={patchesAdmit}, " +
					$"targets={exactStarts}, client={started.AllowsClientSubmission}");
		}

		[UnitTest(
			name: "Protocol 12 blocks save and baseline capture while FocusTarget is pending",
			category: "Determinism")]
		public static UnitTestResult FocusTargetPendingGatesPersistence()
		{
			MethodInfo busy = AccessTools.PropertyGetter(
				typeof(DeterministicBaselineReadiness),
				nameof(DeterministicBaselineReadiness.IsBusy));
			bool saveWaits = ReflectionExecutionGraph.Reaches(
				                 AccessTools.Method(
					                 typeof(DeterministicSaveCoordinator), "RunReady"), busy)
			                 && ReflectionExecutionGraph.Reaches(
				                 AccessTools.Method(
					                 typeof(DeterministicSaveDeferralPatch), "Prefix"), busy);
			bool baselineWaits = ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(DeterministicSimulation), "CaptureBaseline"),
				AccessTools.Method(
					typeof(DeterministicBaselineReadiness), "RequireQuiescent"));
			bool lifecycle = FocusTargetPendingLifecycleIsClosed();
			bool busyWhilePending;
			try
			{
				DeterministicPresentationContext.Reset();
				DeterministicPresentationContext.BeginFocusTarget();
				busyWhilePending = DeterministicBaselineReadiness.IsBusy;
			}
			finally
			{
				DeterministicPresentationContext.CompleteFocusTarget();
			}
			bool clears = !DeterministicBaselineReadiness.IsBusy;

			return saveWaits && baselineWaits && lifecycle && busyWhilePending && clears
				? UnitTestResult.Pass("FocusTarget pending state gates and releases persistence")
				: UnitTestResult.Fail(
					$"Focus persistence gate drifted: save={saveWaits}, baseline={baselineWaits}, " +
					$"lifecycle={lifecycle}, busy={busyWhilePending}, clears={clears}");
		}

		[UnitTest(
			name: "Protocol 12 warp revalidates its worker after one deterministic tick",
			category: "Determinism")]
		public static UnitTestResult WarpUsesWorkerAndDeterministicFallback()
		{
			var methods = WarpMethods();
			FieldInfo worker = AccessTools.Field(typeof(WarpPortal), "worker");
			MethodInfo workerGetter = AccessTools.PropertyGetter(
				typeof(WarpPortal), "worker");

			bool readsWorker = ReferencesField(methods.RunWarp, worker)
			                   || ReflectionExecutionGraph.Reaches(
				                   methods.RunWarp, workerGetter);
			bool spawnsFallback = ReflectionExecutionGraph.ReachesType(
				methods.RunWarp, typeof(WorldGenSpawner));
			bool schedulesWarp = ReflectionExecutionGraph.Reaches(
				methods.RunWarp, AccessTools.Method(
					typeof(DeterministicGameplayCoroutineScheduler), "Start"));
			bool packetOwned = WarpPathIsPacketOwned(methods);
			bool rechecksWorker = ReflectionExecutionGraph.Reaches(
				methods.MoveNext, workerGetter);
			bool selfPresentation = ReflectionExecutionGraph.Reaches(
				methods.RunWarp, AccessTools.PropertyGetter(
					typeof(DeterministicCommandContext),
					nameof(DeterministicCommandContext.IssuedBySelf)));
			bool yieldsBeforeCancel = WarpCancellationYieldsOneTick(methods.RunTask);

			return readsWorker && spawnsFallback && schedulesWarp
			       && packetOwned && rechecksWorker && selfPresentation
			       && yieldsBeforeCancel
				? UnitTestResult.Pass("Warp rechecks worker identity after its deterministic delay")
				: UnitTestResult.Fail(
					$"Warp contract drifted: worker={readsWorker}, " +
					$"fallback={spawnsFallback}, scheduler={schedulesWarp}, " +
					$"packet={packetOwned}, recheck={rechecksWorker}, " +
					$"self={selfPresentation}, cancel={yieldsBeforeCancel}");
		}

		private static Type[] ApprovedFocusTypes() =>
			new[]
			{
				typeof(MegaBrainTank.StatesInstance),
				typeof(HijackedHeadquarters.Instance),
				typeof(GravitasCreatureManipulator.Instance),
				typeof(LonelyMinionHouse.Instance)
			};

		private static bool FocusPatchesUseAdmission(MethodInfo startPrefix) =>
			ReflectionExecutionGraph.Reaches(
				AccessTools.Method(typeof(DeterministicFocusTargetPatch), "Prefix"),
				AccessTools.Method(
					typeof(DeterministicGameplayEventPacket), "IsApprovedFocusCallback"))
			&& ReflectionExecutionGraph.Reaches(
				startPrefix, AccessTools.Method(
					typeof(DeterministicGameplayEventPacket), "IsApprovedFocusStart"))
			&& ReflectionExecutionGraph.Reaches(
				startPrefix, AccessTools.Method(
					typeof(DeterministicGameplayEventPacket), "Submit"));

		private static bool FocusStartTargetsAreExact()
		{
			var actual = ((IEnumerable<MethodBase>)AccessTools.Method(
					typeof(DeterministicFocusTargetStartPatch), "TargetMethods")
				.Invoke(null, null))
				.Select(method => $"{method.DeclaringType.FullName}.{method.Name}")
				.ToHashSet();
			string[] expected =
			{
				$"{typeof(MegaBrainTank.StatesInstance).FullName}.ShowEventCompleteUI",
				$"{typeof(HijackedHeadquarters.Instance).FullName}.CompleteStory",
				$"{typeof(GravitasCreatureManipulator.Instance).FullName}.UnlockMorphMode",
				$"{typeof(LonelyMinionHouse.Instance).FullName}.PlayIntroSequence"
			};
			return actual.SetEquals(expected);
		}

		private static bool FocusTargetPendingLifecycleIsClosed()
		{
			MethodInfo begin = AccessTools.Method(
				typeof(DeterministicPresentationContext), "BeginFocusTarget");
			MethodInfo complete = AccessTools.Method(
				typeof(DeterministicPresentationContext), "CompleteFocusTarget");
			return ReflectionExecutionGraph.Reaches(
				       AccessTools.Method(
					       typeof(DeterministicFocusTargetPatch), "Prefix"), begin)
			       && ReflectionExecutionGraph.Reaches(
				       AccessTools.Method(
					       typeof(DeterministicFocusTargetPatch), "Prefix"), complete)
			       && ReflectionExecutionGraph.Reaches(
				       AccessTools.Method(
					       typeof(DeterministicFocusTargetCancelPatch), "Finalizer"), complete);
		}

		private static (
			MethodInfo RunWarp,
			MethodInfo RunTask,
			MethodInfo MoveNext,
			MethodInfo DelayedWarp) WarpMethods()
		{
			MethodInfo runTask = AccessTools.Method(
				typeof(DeterministicGameplayEventPacket), "RunWarpTask");
			Type stateMachine = runTask
				.GetCustomAttribute<IteratorStateMachineAttribute>()
				?.StateMachineType;
			return (
				AccessTools.Method(typeof(DeterministicGameplayEventPacket), "RunWarp"),
				runTask,
				AccessTools.Method(stateMachine, "MoveNext"),
				AccessTools.Method(typeof(WarpPortal), "DelayedWarp"));
		}

		private static bool WarpPathIsPacketOwned(
			(MethodInfo RunWarp, MethodInfo RunTask, MethodInfo MoveNext,
				MethodInfo DelayedWarp) methods) =>
			ReflectionExecutionGraph.Reaches(methods.RunWarp, methods.RunTask)
			&& !ReflectionExecutionGraph.Reaches(
				methods.RunWarp, methods.DelayedWarp)
			&& !ReflectionExecutionGraph.Reaches(
				methods.MoveNext, methods.DelayedWarp);

		private static bool WarpCancellationYieldsOneTick(MethodInfo runTask)
		{
			var cancelled = (IEnumerator)runTask.Invoke(
				null, new object[] { null, null, null });
			return cancelled.MoveNext() && cancelled.Current == null
			       && !cancelled.MoveNext();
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

		private static bool ReferencesField(MethodInfo method, FieldInfo field)
		{
			byte[] il = method?.GetMethodBody()?.GetILAsByteArray();
			if (il == null || field == null)
				return false;
			for (int index = 0; index <= il.Length - TokenInstructionSize; index++)
				if ((il[index] == LoadFieldOpcode
				     || il[index] == LoadStaticFieldOpcode)
				    && BitConverter.ToInt32(il, index + 1) == field.MetadataToken)
					return true;
			return false;
		}
	}
}
