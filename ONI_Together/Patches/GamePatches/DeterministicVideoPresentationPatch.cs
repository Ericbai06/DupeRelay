using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using FMODUnity;
using HarmonyLib;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using UnityEngine;

namespace ONI_Together.Patches.GamePatches
{
	[HarmonyPatch]
	internal static class DeterministicVideoSequencePatch
	{
		private static readonly MethodInfo StartScreen = AccessTools.Method(
			typeof(GameScreenManager), "StartScreen",
			new[]
			{
				typeof(GameObject), typeof(GameObject),
				typeof(GameScreenManager.UIRenderTarget)
			});
		private static readonly FieldInfo OnStop =
			AccessTools.Field(typeof(VideoScreen), nameof(VideoScreen.OnStop));
		private static readonly MethodInfo StartReplacement =
			AccessTools.Method(
				typeof(DeterministicVideoSequenceAdapter),
				nameof(DeterministicVideoSequenceAdapter.StartScreen));
		private static readonly MethodInfo ResolveReplacement =
			AccessTools.Method(
				typeof(DeterministicVideoSequenceAdapter),
				nameof(DeterministicVideoSequenceAdapter.ResolveVideoScreen));
		private static readonly MethodInfo PlayShortReplacement =
			AccessTools.Method(
				typeof(DeterministicVideoSequenceAdapter),
				nameof(DeterministicVideoSequenceAdapter.PlayShortWithVictoryLoop));
		private static readonly MethodInfo PlayVictoryReplacement =
			AccessTools.Method(
				typeof(DeterministicVideoSequenceAdapter),
				nameof(DeterministicVideoSequenceAdapter.PlayVictoryLoop));
		private static readonly MethodInfo ReadOnStopReplacement =
			AccessTools.Method(
				typeof(DeterministicVideoSequenceAdapter),
				nameof(DeterministicVideoSequenceAdapter.ReadOnStop));
		private static readonly MethodInfo WriteOnStopReplacement =
			AccessTools.Method(
				typeof(DeterministicVideoSequenceAdapter),
				nameof(DeterministicVideoSequenceAdapter.WriteOnStop));

		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return MoveNext(typeof(ThrivingSequence));
			yield return MoveNext(typeof(ArtifactSequence));
			yield return MoveNext(typeof(FindingMinnowCompleteSequence));
			yield return MoveNext(typeof(LargeImpactorDestroyedSequence));
			yield return MoveNext(typeof(EnterTemporalTearSequence));
			yield return MoveNext(typeof(ReachedDistantPlanetSequence));
			yield return MoveNext(typeof(GeothermalVictorySequence));
		}

		private static MethodBase MoveNext(Type owner)
		{
			MethodInfo sequence = AccessTools.Method(owner, "Sequence")
			                      ?? throw new MissingMethodException(owner.FullName, "Sequence");
			return AccessTools.EnumeratorMoveNext(sequence)
			       ?? throw new MissingMethodException(sequence.ReturnType.FullName, "MoveNext");
		}

		private static IEnumerable<CodeInstruction> Transpiler(
			IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
		{
			var rewritten = new List<CodeInstruction>(instructions);
			var counts = new ReplacementCounts();
			foreach (CodeInstruction instruction in rewritten)
				Rewrite(instruction, counts);
			counts.RequireExact(__originalMethod);
			return rewritten;
		}

		private static void Rewrite(
			CodeInstruction instruction, ReplacementCounts counts)
		{
			if (instruction.operand is MethodInfo method)
				RewriteCall(instruction, method, counts);
			else if (instruction.operand as FieldInfo == OnStop)
				RewriteOnStop(instruction, counts);
		}

		private static void RewriteCall(
			CodeInstruction instruction, MethodInfo method,
			ReplacementCounts counts)
		{
			if (method == StartScreen)
				ReplaceCall(instruction, StartReplacement, ref counts.Start);
			else if (IsVideoGetComponent(method))
				ReplaceCall(instruction, ResolveReplacement, ref counts.Resolve);
			else if (method.DeclaringType == typeof(VideoScreen)
			         && method.Name == nameof(VideoScreen.PlayShortWithVictoryLoop))
				ReplaceCall(instruction, PlayShortReplacement, ref counts.Play);
			else if (method.DeclaringType == typeof(VideoScreen)
			         && method.Name == nameof(VideoScreen.PlayVictoryLoop))
				ReplaceCall(instruction, PlayVictoryReplacement, ref counts.Play);
		}

		private static bool IsVideoGetComponent(MethodInfo method)
			=> method.Name == nameof(Component.GetComponent)
			   && method.IsGenericMethod
			   && method.GetGenericArguments().Length == 1
			   && method.GetGenericArguments()[0] == typeof(VideoScreen);

		private static void RewriteOnStop(
			CodeInstruction instruction, ReplacementCounts counts)
		{
			if (instruction.opcode == OpCodes.Ldfld)
				ReplaceCall(instruction, ReadOnStopReplacement, ref counts.ReadOnStop);
			else if (instruction.opcode == OpCodes.Stfld)
				ReplaceCall(instruction, WriteOnStopReplacement, ref counts.WriteOnStop);
		}

		private static void ReplaceCall(
			CodeInstruction instruction, MethodInfo replacement, ref int count)
		{
			instruction.opcode = OpCodes.Call;
			instruction.operand = replacement;
			count++;
		}

		private sealed class ReplacementCounts
		{
			internal int Start;
			internal int Resolve;
			internal int Play;
			internal int ReadOnStop;
			internal int WriteOnStop;

			internal void RequireExact(MethodBase original)
			{
				int handlers = original.DeclaringType?.FullName?.Contains(
					               "FindingMinnowCompleteSequence") == true
				               || original.DeclaringType?.FullName?.Contains(
					               "LargeImpactorDestroyedSequence") == true
					? 2
					: 1;
				if (Start != 1 || Resolve != 1 || Play != 1
				    || ReadOnStop != handlers || WriteOnStop != handlers)
					throw new InvalidOperationException(
						$"Video presentation IL mismatch in {original.DeclaringType?.FullName}: "
						+ $"start={Start},resolve={Resolve},play={Play},"
						+ $"read={ReadOnStop},write={WriteOnStop},expectedHandlers={handlers}");
			}
		}
	}

	internal static class DeterministicVideoSequenceAdapter
	{
		private sealed class Registration
		{
			internal VideoScreen Screen;
			internal System.Action Callback;
		}

		private static readonly List<Registration> Registrations = new();
		private static long _lifecycleGeneration;
		[ThreadStatic] private static VideoScreen _pendingScreen;

		internal static KScreen StartScreen(
			GameScreenManager manager, GameObject prefab, GameObject parent,
			GameScreenManager.UIRenderTarget renderTarget)
		{
			if (MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
				    out RuntimeSessionStatus runtime)
			    && runtime.Role == MultiplayerRuntimeRole.Client
			    && prefab == ScreenPrefabs.Instance.VideoScreen.gameObject)
				return null;
			return manager.StartScreen(prefab, parent, renderTarget);
		}

		internal static VideoScreen ResolveVideoScreen(KScreen screen)
		{
			_pendingScreen = screen == null
				? null
				: screen.GetComponent<VideoScreen>();
			return null;
		}

		internal static void PlayShortWithVictoryLoop(
			VideoScreen screen, string shortVideo, string message,
			string victoryAchievement, string loopVideo, bool showAchievements,
			EventReference overrideAudioSnapshot)
		{
			(screen ?? _pendingScreen)?.PlayShortWithVictoryLoop(
				shortVideo, message, victoryAchievement, loopVideo,
				showAchievements, overrideAudioSnapshot);
		}

		internal static void PlayVictoryLoop(
			VideoScreen screen, string message, string victoryAchievement,
			string loopVideo, bool showAchievements,
			EventReference overrideAudioSnapshot, bool fadeIn)
		{
			(screen ?? _pendingScreen)?.PlayVictoryLoop(
				message, victoryAchievement, loopVideo,
				showAchievements, overrideAudioSnapshot, fadeIn);
		}

		internal static System.Action ReadOnStop(VideoScreen screen)
			=> (screen ?? _pendingScreen)?.OnStop;

		internal static void WriteOnStop(
			VideoScreen screen, System.Action callback)
		{
			VideoScreen target = screen ?? _pendingScreen;
			_pendingScreen = null;
			if (target == null)
				return;
			long generation = _lifecycleGeneration;
			System.Action oneShot = null;
			oneShot = () =>
			{
				RemoveRegistration(target, oneShot);
				if (generation == _lifecycleGeneration)
					callback?.Invoke();
			};
			target.OnStop = oneShot;
			Registrations.Add(new Registration
			{
				Screen = target,
				Callback = oneShot,
			});
		}

		internal static void ClearPendingScreen()
			=> _pendingScreen = null;

		internal static void ResetSessionState()
		{
			_lifecycleGeneration++;
			_pendingScreen = null;
			foreach (Registration registration in Registrations)
				if (registration.Screen != null)
					registration.Screen.OnStop =
						(System.Action)Delegate.Remove(
							registration.Screen.OnStop,
							registration.Callback);
			Registrations.Clear();
		}

		private static void RemoveRegistration(
			VideoScreen screen, System.Action callback)
		{
			screen.OnStop = (System.Action)Delegate.Remove(
				screen.OnStop, callback);
			for (int index = Registrations.Count - 1; index >= 0; index--)
				if (Registrations[index].Screen == screen
				    && Registrations[index].Callback == callback)
					Registrations.RemoveAt(index);
		}
	}
}
