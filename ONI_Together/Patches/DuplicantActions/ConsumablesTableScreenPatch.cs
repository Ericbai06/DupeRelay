using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;
using ONI_Together.Patches.Social;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.DuplicantActions
{
    [HarmonyPatch(typeof(ConsumablesTableScreen), nameof(ConsumablesTableScreen.set_value_consumable_info))]
    public static class ConsumablesTableScreenPatch
    {
        public static bool Prefix(GameObject widget_go, TableScreen.ResultValues new_value, ConsumablesTableScreen __instance)
        {
            using var _ = Profiler.Scope();

            if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
                    out SocialHarmonyIngressBindings bindings))
                return true;


            TableRow                  widgetRow    = __instance.GetWidgetRow(widget_go);
            ConsumableInfoTableColumn widgetColumn = __instance.GetWidgetColumn(widget_go) as ConsumableInfoTableColumn;
            if (widgetRow == null || widgetColumn == null)
                return false;

            IConsumableUIItem consumableInfo = widgetColumn.consumable_info;
			ConsumablePermissionValue value = new_value switch
			{
				TableScreen.ResultValues.False => ConsumablePermissionValue.Forbidden,
				TableScreen.ResultValues.True => ConsumablePermissionValue.Permitted,
				TableScreen.ResultValues.ConditionalGroup =>
					ConsumablePermissionValue.ConditionalGroup,
				_ => throw new System.ArgumentOutOfRangeException(nameof(new_value))
			};
			if (widgetRow.rowType == TableRow.RowType.Default)
			{
				return SocialProposalSubmission.ShouldRunOriginal(
					bindings.ConsumablePolicy,
					SocialContractIds.ConsumableDefaultProposal,
					new ConsumableDefaultProposal(consumableInfo.ConsumableId, value));
			}
			MinionIdentity minion = widgetRow.GetIdentity() as MinionIdentity;
			if (!SocialProposalSubmission.TryCapture(
					minion?.gameObject, CommandScope.Entity, out SyncTargetId target))
				return false;
			return SocialProposalSubmission.ShouldRunOriginal(
				bindings.ConsumablePolicy,
				SocialContractIds.ConsumableMinionProposal,
				new ConsumableMinionProposal(
					target, consumableInfo.ConsumableId, value));
        }
    }
}
