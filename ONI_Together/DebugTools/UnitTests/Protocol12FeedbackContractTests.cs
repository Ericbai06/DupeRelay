using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.Determinism;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class Protocol12FeedbackContractTests
	{
		[UnitTest(
			name: "Protocol 12 gates the complete deterministic camera presentation surface",
			category: "Determinism")]
		public static UnitTestResult CameraFeedbackSurfaceIsExact()
		{
			var expected = new HashSet<string>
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
				"set_OrthographicSize"
			};
			HashSet<string> actual = TargetNames(
				typeof(DeterministicCameraFeedbackPatch));
			bool gated = PrefixUsesFeedbackGate(
				typeof(DeterministicCameraFeedbackPatch));

			return actual.SetEquals(expected) && gated
				? UnitTestResult.Pass("Every camera fade, world, zoom, and control method is gated")
				: UnitTestResult.Fail(
					$"Camera feedback surface drifted: actual={string.Join(",", actual)}, gate={gated}");
		}

		[UnitTest(
			name: "Protocol 12 gates audio, music, video, and event popup presentation",
			category: "Determinism")]
		public static UnitTestResult ExtendedFeedbackSurfaceIsExact()
		{
			bool audioMixer = HasExactTargets(
				typeof(DeterministicAudioMixerFeedbackPatch), "Start", "Stop");
			bool music = HasExactTargets(
				typeof(DeterministicMusicFeedbackPatch), "PlaySong", "StopSong");
			bool video = HasExactTargets(
				typeof(DeterministicVideoScreenFeedbackPatch),
				"PlayShortWithVictoryLoop", "PlayVictoryLoop");
			bool popup = HasExactTargets(
				typeof(DeterministicEventPopupFeedbackPatch), "ShowPopup");
			Type[] prefixPatches =
			{
				typeof(DeterministicAudioMixerFeedbackPatch),
				typeof(DeterministicMusicFeedbackPatch),
				typeof(DeterministicVideoScreenFeedbackPatch),
				typeof(DeterministicEventPopupFeedbackPatch)
			};
			bool gated = prefixPatches.All(PrefixUsesFeedbackGate);

			return audioMixer && music && video && popup && gated
				? UnitTestResult.Pass("Extended deterministic presentation exits are gated")
				: UnitTestResult.Fail(
					$"Feedback surface drifted: mixer={audioMixer}, music={music}, " +
					$"video={video}, popup={popup}, gate={gated}");
		}

		[UnitTest(
			name: "Protocol 12 presentation feedback runs only on the transport host",
			category: "Determinism")]
		public static UnitTestResult PresentationFeedbackIsHostOnly()
		{
			bool originalHost = MultiplayerSession.IsTransportHost;
			bool clientBlocked;
			bool hostAllowed;
			bool outsideAllowed;
			try
			{
				DeterministicPresentationContext.Reset();
				MultiplayerSession.SetTransportHost(false);
				DeterministicPresentationContext.Enter();
				clientBlocked = !DeterministicFeedbackGate.ShouldRun();
				MultiplayerSession.SetTransportHost(true);
				hostAllowed = DeterministicFeedbackGate.ShouldRun();
				DeterministicPresentationContext.Exit();
				outsideAllowed = DeterministicFeedbackGate.ShouldRun();
			}
			finally
			{
				DeterministicPresentationContext.Reset();
				MultiplayerSession.SetTransportHost(originalHost);
			}
			MethodInfo gate = AccessTools.Method(
				typeof(DeterministicFeedbackGate), "ShouldRun");
			bool checksRemoteCommand = ReflectionExecutionGraph.Reaches(
				gate, AccessTools.PropertyGetter(
					typeof(DeterministicCommandContext), "SuppressRemoteFeedback"));

			return clientBlocked && hostAllowed && outsideAllowed && checksRemoteCommand
				? UnitTestResult.Pass("Presentation scope feedback is host-only and command-gated")
				: UnitTestResult.Fail(
					$"Presentation gate drifted: client={clientBlocked}, host={hostAllowed}, " +
					$"outside={outsideAllowed}, command={checksRemoteCommand}");
		}

		private static bool HasExactTargets(Type patch, params string[] expected) =>
			TargetNames(patch).SetEquals(expected);

		private static HashSet<string> TargetNames(Type patch) =>
			((IEnumerable<MethodBase>)AccessTools.Method(patch, "TargetMethods")
				.Invoke(null, null))
			.Select(method => method.Name)
			.ToHashSet();

		private static bool PrefixUsesFeedbackGate(Type patch) =>
			UsesFeedbackGate(patch, "Prefix");

		private static bool UsesFeedbackGate(Type patch, string methodName) =>
			ReflectionExecutionGraph.Reaches(
				AccessTools.Method(patch, methodName),
				AccessTools.Method(typeof(DeterministicFeedbackGate), "ShouldRun"));
	}
}
