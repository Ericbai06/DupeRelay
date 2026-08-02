using HarmonyLib;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.Patches.World
{
    public class MeterScreenPatches
    {
        [HarmonyPatch(typeof(MeterScreen), nameof(MeterScreen.OnRedAlertClick))]
        public static class MeterScreen_RedAlertPatch
        {
            public static bool IsSyncing = false;

            [HarmonyPrefix]
            public static bool Prefix()
            {
                if (IsSyncing || !HasP13SessionRole()) return true;

				bool state = !ClusterManager.Instance.activeWorld.AlertManager
					.IsRedAlertToggledOn();
				return WorldProposalSubmission.SubmitRedAlert(
					ClusterManager.Instance.activeWorldId, state);
            }

            private static bool HasP13SessionRole()
                => MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
                    out RuntimeSessionStatus status) && status.IsRoleBound;
        }
    }
}
