using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using Shared.Profiling;

namespace ONI_Together.Patches.Social
{
	public static class SchedulePatch
	{
		[HarmonyPatch(typeof(ScheduleScreen), nameof(ScheduleScreen.OnAddScheduleClick))]
		public static class OnAddScheduleClickPatch
		{
			public static bool Prefix()
			{
				using var _ = Profiler.Scope();
				if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
						out SocialHarmonyIngressBindings bindings))
					return true;
				return SocialProposalSubmission.ShouldRunOriginal(
					bindings.ScheduleAdd,
					SocialContractIds.ScheduleAddProposal,
					new ScheduleAddProposal(false, 0));
			}
		}
	}
}
