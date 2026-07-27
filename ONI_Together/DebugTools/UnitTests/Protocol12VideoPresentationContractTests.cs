using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	internal static class Protocol12VideoPresentationContractTests
	{
		[UnitTest(
			name: "Protocol 12 rewrites the exact deterministic video sequence surface",
			category: "Determinism")]
		public static UnitTestResult VideoSequenceTranspilerIsExact()
		{
			// Given
			MethodInfo transpiler = AccessTools.Method(
				typeof(DeterministicVideoSequencePatch), "Transpiler");
			MethodBase[] targets = PatchTargets(typeof(DeterministicVideoSequencePatch));

			// When
			HashSet<string> owners = targets.Select(OuterOwner).ToHashSet();
			MethodBase normal = FindTarget(targets, nameof(ArtifactSequence));
			MethodBase finding = FindTarget(targets, nameof(FindingMinnowCompleteSequence));
			MethodBase impactor = FindTarget(targets, nameof(LargeImpactorDestroyedSequence));
			bool exactTargets = owners.SetEquals(ExpectedVideoOwners());
			bool normalRewrite = RewritesExactPattern(transpiler, normal, 1);
			bool waitsPreserved = RewritesExactPattern(transpiler, finding, 2)
			                      && RewritesExactPattern(transpiler, impactor, 2);
			bool failsFast = RejectsIncompletePattern(transpiler, normal);

			// Then
			return exactTargets && normalRewrite && waitsPreserved && failsFast
				? UnitTestResult.Pass("Seven video state machines use exact fail-fast rewrites")
				: UnitTestResult.Fail(
					$"Video rewrite drifted: targets={string.Join(",", owners)}, " +
					$"normal={normalRewrite}, waits={waitsPreserved}, failFast={failsFast}");
		}

		[UnitTest(
			name: "Protocol 12 video adapter preserves deterministic iterator hashes",
			category: "Determinism")]
		public static UnitTestResult VideoSequenceAdapterIsHashStable()
		{
			// Given
			Type adapter = typeof(DeterministicVideoSequenceAdapter);
			MethodInfo start = AccessTools.Method(adapter, "StartScreen");
			MethodInfo resolve = AccessTools.Method(adapter, "ResolveVideoScreen");
			MethodInfo read = AccessTools.Method(adapter, "ReadOnStop");
			MethodInfo write = AccessTools.Method(adapter, "WriteOnStop");
			FieldInfo pending = AccessTools.Field(adapter, "_pendingScreen");

			// When
			bool scoped = UsesPresentationRole(start);
			bool iteratorNull = resolve?.Invoke(null, new object[] { null }) == null
			                    && AlwaysReturnsNull(resolve)
			                    && WritesField(resolve, pending);
			bool threadLocal = pending?.IsDefined(typeof(ThreadStaticAttribute), false) == true;
			bool nullSafe = read?.Invoke(null, new object[] { null }) == null
			                && InvokesWithNullScreen(write)
			                && InvokesWithNullScreen(AccessTools.Method(
				                adapter, "PlayShortWithVictoryLoop"))
			                && InvokesWithNullScreen(AccessTools.Method(
				                adapter, "PlayVictoryLoop"));
			bool oneShot = ClearsPending(write, pending)
			               && ReflectionExecutionGraph.Reaches(
				               write, AccessTools.Method(
					               typeof(Delegate), nameof(Delegate.Remove)))
			               && ReflectionExecutionGraph.Reaches(
				               write, AccessTools.Method(
					               typeof(System.Action), nameof(System.Action.Invoke)));
			bool presentationTargets = PresentationTargetsAreExact();

			// Then
			return scoped && iteratorNull && threadLocal && nullSafe
			       && oneShot && presentationTargets
				? UnitTestResult.Pass("Video state stays out of iterator hashes and callbacks self-remove")
				: UnitTestResult.Fail(
					$"Video adapter drifted: scoped={scoped}, iteratorNull={iteratorNull}, " +
					$"threadLocal={threadLocal}, nullSafe={nullSafe}, " +
					$"oneShot={oneShot}, presentation={presentationTargets}");
		}

		private static MethodBase[] PatchTargets(Type patch) =>
			((IEnumerable<MethodBase>)AccessTools.Method(
					patch, "TargetMethods").Invoke(null, null))
				.ToArray();

		private static MethodBase FindTarget(
			IEnumerable<MethodBase> targets, string owner) =>
			targets.Single(target => OuterOwner(target) == owner);

		private static string OuterOwner(MethodBase target) =>
			target.DeclaringType?.DeclaringType?.Name
			?? target.DeclaringType?.Name
			?? string.Empty;

		private static HashSet<string> ExpectedVideoOwners() => new()
		{
			nameof(ArtifactSequence),
			nameof(EnterTemporalTearSequence),
			nameof(FindingMinnowCompleteSequence),
			nameof(GeothermalVictorySequence),
			nameof(LargeImpactorDestroyedSequence),
			nameof(ReachedDistantPlanetSequence),
			nameof(ThrivingSequence)
		};

		private static bool RewritesExactPattern(
			MethodInfo transpiler, MethodBase target, int handlerPairs)
		{
			CodeInstruction wait = new(
				OpCodes.Newobj, AccessTools.Constructor(
					typeof(UnityEngine.WaitUntil), new[] { typeof(Func<bool>) }));
			List<CodeInstruction> input = VideoPattern(handlerPairs);
			input.Add(wait);
			CodeInstruction[] output = Transpile(transpiler, input, target);
			HashSet<string> replacements = output
				.Select(instruction => instruction.operand)
				.OfType<MethodInfo>()
				.Where(method => method.DeclaringType ==
				                 typeof(DeterministicVideoSequenceAdapter))
				.Select(method => method.Name)
				.ToHashSet();
			return replacements.SetEquals(new[]
			       {
				       "StartScreen", "ResolveVideoScreen",
				       "PlayShortWithVictoryLoop", "ReadOnStop", "WriteOnStop"
			       })
			       && output.Contains(wait);
		}

		private static List<CodeInstruction> VideoPattern(int handlerPairs)
		{
			MethodInfo getVideo = AccessTools.GetDeclaredMethods(
					typeof(UnityEngine.Component))
				.Single(method => method.Name == nameof(UnityEngine.Component.GetComponent)
				                  && method.IsGenericMethodDefinition
				                  && method.GetParameters().Length == 0)
				.MakeGenericMethod(typeof(VideoScreen));
			var result = new List<CodeInstruction>
			{
				new(OpCodes.Callvirt, AccessTools.Method(
					typeof(GameScreenManager), "StartScreen",
					new[]
					{
						typeof(UnityEngine.GameObject), typeof(UnityEngine.GameObject),
						typeof(GameScreenManager.UIRenderTarget)
					})),
				new(OpCodes.Callvirt, getVideo),
				new(OpCodes.Callvirt, AccessTools.Method(
					typeof(VideoScreen), nameof(VideoScreen.PlayShortWithVictoryLoop)))
			};
			FieldInfo onStop = AccessTools.Field(
				typeof(VideoScreen), nameof(VideoScreen.OnStop));
			for (int index = 0; index < handlerPairs; index++)
				result.AddRange(new[]
				{
					new CodeInstruction(OpCodes.Ldfld, onStop),
					new CodeInstruction(OpCodes.Stfld, onStop)
				});
			return result;
		}

		private static CodeInstruction[] Transpile(
			MethodInfo transpiler,
			IEnumerable<CodeInstruction> input,
			MethodBase target) =>
			((IEnumerable<CodeInstruction>)transpiler.Invoke(
				null, new object[] { input, target })).ToArray();

		private static bool RejectsIncompletePattern(
			MethodInfo transpiler, MethodBase target)
		{
			try
			{
				Transpile(transpiler, Array.Empty<CodeInstruction>(), target);
				return false;
			}
			catch (TargetInvocationException exception)
			{
				return exception.InnerException is InvalidOperationException;
			}
		}

		private static bool UsesPresentationRole(MethodInfo start) =>
			ReflectionExecutionGraph.Reaches(
				start, AccessTools.PropertyGetter(
					typeof(DeterministicSimulation), "ControlsSimulation"))
			&& ReflectionExecutionGraph.Reaches(
				start, AccessTools.PropertyGetter(
					typeof(MultiplayerSession), "IsTransportHost"));

		private static bool AlwaysReturnsNull(MethodInfo method)
		{
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(method);
			return instructions.Count >= 2
			       && instructions[^2].Code == OpCodes.Ldnull
			       && instructions[^1].Code == OpCodes.Ret;
		}

		private static bool ClearsPending(MethodInfo method, FieldInfo field)
		{
			IReadOnlyList<ReflectedIlInstruction> instructions =
				ReflectionExecutionGraph.ReadInstructions(method);
			for (int index = 1; index < instructions.Count; index++)
				if (instructions[index - 1].Code == OpCodes.Ldnull
				    && IsField(method, instructions[index], field))
					return true;
			return false;
		}

		private static bool WritesField(MethodInfo method, FieldInfo field) =>
			ReflectionExecutionGraph.ReadInstructions(method)
				.Any(instruction => instruction.Code == OpCodes.Stsfld
				                    && IsField(method, instruction, field));

		private static bool IsField(
			MethodBase owner,
			ReflectedIlInstruction instruction,
			FieldInfo expected)
		{
			if (instruction.Code.OperandType != OperandType.InlineField
			    || instruction.Operand is not byte[] raw)
				return false;
			try
			{
				return owner.Module.ResolveField(BitConverter.ToInt32(raw, 0))
				       == expected;
			}
			catch (ArgumentException)
			{
				return false;
			}
		}

		private static bool InvokesWithNullScreen(MethodInfo method)
		{
			if (method == null)
				return false;
			object[] arguments = method.GetParameters()
				.Select(parameter => parameter.ParameterType.IsValueType
					? Activator.CreateInstance(parameter.ParameterType)
					: null)
				.ToArray();
			try
			{
				method.Invoke(null, arguments);
				return true;
			}
			catch (TargetInvocationException)
			{
				return false;
			}
		}

		private static bool PresentationTargetsAreExact()
		{
			HashSet<string> owners = PatchTargets(
					typeof(DeterministicPresentationCoroutinePatch))
				.Select(OuterOwner)
				.ToHashSet();
			var expected = new HashSet<string>(ExpectedVideoOwners())
			{
				"LargeImpactorRevealSequence",
				nameof(FocusTargetSequence)
			};
			return owners.SetEquals(expected);
		}
	}
}
