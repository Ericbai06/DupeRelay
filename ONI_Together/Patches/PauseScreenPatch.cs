using HarmonyLib;
using ONI_Together.Multiplayer.Integration.Bootstrap;
using ONI_Together.UI;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Shared.Profiling;
using UnityEngine.Events;

namespace ONI_Together.Patches
{
	[HarmonyPatch]
	public static class PauseScreenPatch
	{
		[HarmonyPatch(typeof(PauseScreen), "ConfigureButtonInfos")]
		public static class PauseScreen_AddInviteButton
		{
			public static void Postfix(PauseScreen __instance)
			{
				using var _ = Profiler.Scope();
				if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
						out RuntimeSessionStatus status)
				    || !status.IsLive)
					return;
				AddButton(__instance, STRINGS.UI.PAUSESCREEN.MULTIPLAYER.LABEL, () =>
				{
					PauseScreen.Instance.Show(false);
					UnityLobbyStateDialogueUI.ShowLobbyStateWindow();
				});
            }
		}

		[HarmonyPatch(typeof(KModalScreen), nameof(KModalScreen.OnShow), new[] { typeof(bool) })]
		public static class ModalPauseScreen_PreventPauses
		{
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
			{
				using var _ = Profiler.Scope();

                var pauseTarget = AccessTools.Method(
					typeof(SpeedControlScreen),
					nameof(SpeedControlScreen.Pause),
					new[] { typeof(bool), typeof(bool) });
                var unpauseTarget = AccessTools.Method(
					typeof(SpeedControlScreen),
					nameof(SpeedControlScreen.Unpause),
					new[] { typeof(bool) });
				var pauseReplacement = AccessTools.Method(
					typeof(ModalPauseScreen_PreventPauses),
					nameof(ModalPauseScreen_PreventPauses.ConditionalPause),
					new[] { typeof(SpeedControlScreen), typeof(bool), typeof(bool) });
				var unpauseReplacement = AccessTools.Method(
					typeof(ModalPauseScreen_PreventPauses),
					nameof(ModalPauseScreen_PreventPauses.ConditionalUnpause),
					new[] { typeof(SpeedControlScreen), typeof(bool) });

                foreach (var inst in insts)
				{
					// Replace the method call to pause or unpause with our method.
					if (inst.Calls(pauseTarget))
					{
						yield return new CodeInstruction(OpCodes.Call, pauseReplacement);
					}
					else if (inst.Calls(unpauseTarget))
					{
						yield return new CodeInstruction(OpCodes.Call, unpauseReplacement);
					}
					else
					{
						yield return inst;
					}
				}
			}

			static void ConditionalPause(SpeedControlScreen inst, bool playSound, bool isCrash)
			{
				using var _ = Profiler.Scope();

				if (HasP13SessionRole()) return;
				inst.Pause(playSound, isCrash);
			}

            static void ConditionalUnpause(SpeedControlScreen inst, bool playSound)
            {
	            using var _ = Profiler.Scope();

				if (HasP13SessionRole()) return;
				inst.Unpause(playSound);
            }

			private static bool HasP13SessionRole()
				=> MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
					out RuntimeSessionStatus status) && status.IsRoleBound;
        }

		private static void AddButton(
			PauseScreen __instance,
			string label,
			System.Action onClicked)
		{
			using var _ = Profiler.Scope();

			var buttonInfos = __instance.buttons.ToList();
            if (buttonInfos.Any(b => b.text == label))
                return; // Ignore duplicates

			int id_x = buttonInfos.FindIndex(b => b.text == "Resume") + 1;
            if (id_x <= 0) id_x = 1;

            buttonInfos.Insert(id_x, new KModalButtonMenu.ButtonInfo(
                    label,
                    new UnityAction(() =>
                    {
						onClicked.Invoke();
                    })
            ));

			__instance.buttons = buttonInfos.ToArray();
        }
	}
}
