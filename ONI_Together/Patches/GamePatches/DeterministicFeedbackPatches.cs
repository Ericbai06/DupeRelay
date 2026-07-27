using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using UnityEngine;

namespace ONI_Together.Patches.GamePatches
{
	internal static class DeterministicFeedbackGate
	{
		internal static bool ShouldRun()
			=> !DeterministicCommandContext.SuppressRemoteFeedback
			   && (!DeterministicPresentationContext.Active
			       || MultiplayerSession.IsTransportHost);
	}

	[HarmonyPatch]
	internal static class DeterministicAudioFeedbackPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(KFMOD)))
				if (method.IsStatic && method.Name.StartsWith("Play"))
					yield return method;
		}

		private static bool Prefix() => DeterministicFeedbackGate.ShouldRun();
	}

	[HarmonyPatch(typeof(Notifier), nameof(Notifier.Add))]
	internal static class DeterministicNotificationFeedbackPatch
	{
		private static bool Prefix() => DeterministicFeedbackGate.ShouldRun();
	}

	[HarmonyPatch]
	internal static class DeterministicCameraFeedbackPatch
	{
		private static readonly HashSet<string> FeedbackMethods = new()
		{
			nameof(CameraController.CameraGoHome),
			nameof(CameraController.CameraGoTo),
			nameof(CameraController.SnapTo),
			nameof(CameraController.SetTargetPos),
			nameof(CameraController.SetTargetPosForWorldChange),
			nameof(CameraController.SetFollowTarget),
			nameof(CameraController.FadeOut),
			nameof(CameraController.FadeIn),
			nameof(CameraController.FadeOutColor),
			nameof(CameraController.FadeInColor),
			nameof(CameraController.SetWorldInteractive),
			nameof(CameraController.SetOverrideZoomSpeed),
			nameof(CameraController.SetMaxOrthographicSize),
			nameof(CameraController.SetPosition),
			"set_DisableUserCameraControl",
			"set_OrthographicSize",
		};

		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(CameraController)))
				if (FeedbackMethods.Contains(method.Name))
					yield return method;
		}

		private static bool Prefix() => DeterministicFeedbackGate.ShouldRun();
	}

	[HarmonyPatch]
	internal static class DeterministicAudioMixerFeedbackPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(
				         typeof(AudioMixer)))
				if (method.Name is "Start" or "Stop")
					yield return method;
		}

		private static bool Prefix()
			=> DeterministicFeedbackGate.ShouldRun();
	}

	[HarmonyPatch]
	internal static class DeterministicMusicFeedbackPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(
				         typeof(MusicManager)))
				if (method.Name is "PlaySong" or "StopSong")
					yield return method;
		}

		private static bool Prefix()
			=> DeterministicFeedbackGate.ShouldRun();
	}

	[HarmonyPatch]
	internal static class DeterministicVideoScreenFeedbackPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(
				         typeof(VideoScreen)))
				if (method.Name is "PlayShortWithVictoryLoop"
				    or "PlayVictoryLoop")
					yield return method;
		}

		private static bool Prefix()
			=> DeterministicFeedbackGate.ShouldRun();
	}

	[HarmonyPatch]
	internal static class DeterministicEventPopupFeedbackPatch
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(
				         typeof(EventInfoScreen)))
				if (method.IsStatic && method.Name == "ShowPopup")
					yield return method;
		}

		private static bool Prefix()
			=> DeterministicFeedbackGate.ShouldRun();
	}

	[HarmonyPatch]
	internal static class DeterministicSelectionFeedbackPatch
	{
		private static readonly HashSet<string> FeedbackMethods = new()
		{
			nameof(SelectTool.Focus),
			nameof(SelectTool.SelectAndFocus),
			nameof(SelectTool.SelectNextFrame),
			nameof(SelectTool.Select),
		};

		private static IEnumerable<MethodBase> TargetMethods()
		{
			foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(SelectTool)))
				if (FeedbackMethods.Contains(method.Name))
					yield return method;
		}

		private static bool Prefix() => DeterministicFeedbackGate.ShouldRun();
	}

	[HarmonyPatch(typeof(ConfirmDialogScreen), nameof(ConfirmDialogScreen.PopupConfirmDialog))]
	internal static class DeterministicDialogFeedbackPatch
	{
		private static bool Prefix() => DeterministicFeedbackGate.ShouldRun();
	}
}
