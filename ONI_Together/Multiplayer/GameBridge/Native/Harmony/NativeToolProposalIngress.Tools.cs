using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Composition;
using ONI_Together.Multiplayer.GameBridge.Tools;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static partial class NativeToolProposalIngress
    {
        private static readonly BuildProposalCodec BuildCodec = new();
        private static readonly CellRangeToolProposalCodec CellRangeCodec = new();
        private static readonly CopySettingsProposalCodec CopySettingsCodec = new();
        private static readonly MoveProposalCodec MoveCodec = new();
        private static readonly EntityPriorityProposalCodec PriorityCodec = new();

        internal static bool AttackPrefix(
            AttackTool __instance,
            Vector3 __0,
            Vector3 __1)
        {
            _ = __instance;
            return EnterTool(
                bindings => bindings.Attack,
                () => CaptureArea(CellRangeToolAction.Attack, __0, __1));
        }

        internal static bool CapturePrefix(
            CaptureTool __instance,
            Vector3 __0,
            Vector3 __1)
        {
            _ = __instance;
            return EnterTool(
                bindings => bindings.Capture,
                () => CaptureArea(CellRangeToolAction.Capture, __0, __1));
        }

        internal static bool BuildPrefix(
            BuildTool __instance,
            int cell,
            BuildingDef ___def,
            IList<Tag> ___selectedElements,
            Orientation ___buildingOrientation,
            string ___facadeID)
        {
            _ = __instance;
            return EnterTool(
                bindings => bindings.Build,
                () => CaptureBuild(
                    cell,
                    ___def,
                    ___selectedElements,
                    ___buildingOrientation,
                    ___facadeID));
        }

        internal static bool UtilityBuildPrefix(
            BaseUtilityBuildTool __instance,
            IList<Tag> ___selectedElements,
            BuildingDef ___def,
            string ___facadeID)
            => EnterTool(
                bindings => bindings.UtilityBuild,
                () => CaptureUtilityBuild(
                    __instance,
                    ___def,
                    ___selectedElements,
                    ___facadeID));

        internal static bool CancelPrefix(
            CancelTool __instance,
            int __0,
            int __1)
            => CellDragPrefix(__instance, CellDragToolKind.Cancel, __0, __1);

        internal static bool ClearPrefix(
            ClearTool __instance,
            int __0,
            int __1)
            => CellDragPrefix(__instance, CellDragToolKind.Clear, __0, __1);

        internal static bool DeconstructPrefix(
            DeconstructTool __instance,
            int __0,
            int __1)
            => CellDragPrefix(__instance, CellDragToolKind.Deconstruct, __0, __1);

        internal static bool DisinfectPrefix(
            DisinfectTool __instance,
            int __0,
            int __1)
            => CellDragPrefix(__instance, CellDragToolKind.Disinfect, __0, __1);

        internal static bool EmptyPipePrefix(
            EmptyPipeTool __instance,
            int __0,
            int __1)
            => CellDragPrefix(__instance, CellDragToolKind.EmptyPipe, __0, __1);

        internal static bool HarvestPrefix(
            HarvestTool __instance,
            int __0,
            int __1)
            => CellDragPrefix(__instance, CellDragToolKind.Harvest, __0, __1);

        internal static bool MopPrefix(
            MopTool __instance,
            int __0,
            int __1)
            => CellDragPrefix(__instance, CellDragToolKind.Mop, __0, __1);

        internal static bool PrioritizePrefix(
            PrioritizeTool __instance,
            int __0,
            int __1)
            => CellDragPrefix(__instance, CellDragToolKind.Prioritize, __0, __1);

        internal static bool CopySettingsPrefix(
            CopySettingsTool __instance,
            int __0,
            int __1,
            GameObject ___sourceGameObject)
        {
            _ = __instance;
            _ = __1;
            if (___sourceGameObject == null)
                return true;
            KPrefabID destination = CopyBuildingSettings.ResolveTarget(
                CopyBuildingSettings.ResolveLayer(___sourceGameObject), __0);
            if (destination == null
                || destination.gameObject == ___sourceGameObject)
                return true;
            return EnterTool(
                bindings => bindings.CopySettings,
                () => CaptureCopySettings(___sourceGameObject, destination.gameObject));
        }

        internal static bool DisconnectPrefix(
            DisconnectTool __instance,
            Vector3 __0,
            Vector3 __1)
        {
            _ = __instance;
            return EnterTool(
                bindings => bindings.Disconnect,
                () => CaptureDisconnect(__0, __1));
        }

        internal static bool DigPrefix(
            int cell,
            int animationDelay,
            ref GameObject __result)
        {
            if (!NativeHarmonyBootstrap.TryGetToolIngressBindings(
                    out ToolHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            HarmonyCallDisposition disposition = bridge.Enter(
                bindings.Dig,
                () => CaptureDig(cell, animationDelay));
            if (disposition == HarmonyCallDisposition.SkipOriginal)
                __result = null;
            return disposition == HarmonyCallDisposition.RunOriginal;
        }

        internal static bool MovePrefix(
            MoveToLocationTool __instance,
            int __0,
            Navigator ___targetNavigator,
            Movable ___targetMovable)
        {
            _ = __instance;
            GameObject target = ___targetNavigator?.gameObject
                ?? ___targetMovable?.gameObject;
            if (target == null)
                return true;
            return EnterTool(
                bindings => bindings.Move,
                () => CaptureMove(target, __0));
        }

        internal static bool EntityPriorityPrefix(
            UserMenuScreen __instance,
            PrioritySetting priority,
            GameObject ___selected)
        {
            _ = __instance;
            if (___selected == null
                || ___selected.GetComponent<Prioritizable>() == null)
                return true;
            return EnterTool(
                bindings => bindings.EntityPriority,
                () => CaptureEntityPriority(___selected, priority));
        }

        private static bool CellDragPrefix(
            DragTool tool,
            CellDragToolKind kind,
            int cell,
            int distanceFromOrigin)
        {
            if (tool == null || !Grid.IsValidCell(cell))
                return true;
            return EnterTool(
                bindings => bindings.CellDrag(kind),
                () => CaptureCellDrag(tool, kind, cell, distanceFromOrigin));
        }

        private static bool EnterTool(
            Func<ToolHarmonyIngressBindings, HarmonyIngressBinding> select,
            Func<NativeProposal> capture)
        {
            if (!NativeHarmonyBootstrap.TryGetToolIngressBindings(
                    out ToolHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;
            return bridge.Enter(select(bindings), capture)
                == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal CaptureArea(
            CellRangeToolAction action,
            Vector3 down,
            Vector3 up)
        {
            Vector2 lower = Vector2.Min(
                new Vector2(down.x, down.y),
                new Vector2(up.x, up.y));
            Vector2 upper = Vector2.Max(
                new Vector2(down.x, down.y),
                new Vector2(up.x, up.y));
            WorldPosition min = RegularizedPosition(lower, true);
            WorldPosition max = RegularizedPosition(upper, false);
            CellRangeToolProposal proposal = CreateCellRangeProposal(
                action,
                min,
                max,
                0,
                0,
                ReadToolPriority(),
                Array.Empty<string>());
            return EncodeCellRange(proposal);
        }

        private static NativeProposal CaptureDisconnect(Vector3 down, Vector3 up)
        {
            Vector2 lower = Vector2.Min(
                new Vector2(down.x, down.y),
                new Vector2(up.x, up.y));
            Vector2 upper = Vector2.Max(
                new Vector2(down.x, down.y),
                new Vector2(up.x, up.y));
            CellRangeToolProposal proposal = CreateCellRangeProposal(
                CellRangeToolAction.Disconnect,
                Position(lower),
                Position(upper),
                0,
                0,
                ReadToolPriority(),
                Array.Empty<string>());
            return EncodeCellRange(proposal);
        }

        private static NativeProposal CaptureCellDrag(
            DragTool tool,
            CellDragToolKind kind,
            int cell,
            int distanceFromOrigin)
        {
            WorldPosition position = CellPosition(cell);
            CellRangeToolProposal proposal = CreateCellRangeProposal(
                ToAction(kind),
                position,
                position,
                distanceFromOrigin,
                0,
                ReadToolPriority(),
                CaptureEnabledFilters(tool));
            return EncodeCellRange(proposal);
        }

        private static NativeProposal CaptureDig(int cell, int animationDelay)
        {
            if (DigTool.Instance == null)
                throw new InvalidOperationException(
                    "Native dig ingress has no active DigTool instance.");
            WorldPosition position = CellPosition(cell);
            CellRangeToolProposal proposal = CreateCellRangeProposal(
                CellRangeToolAction.Dig,
                position,
                position,
                0,
                animationDelay,
                ReadToolPriority(),
                CaptureEnabledFilters(DigTool.Instance));
            return EncodeCellRange(proposal);
        }

        private static NativeProposal CaptureBuild(
            int cell,
            BuildingDef definition,
            IList<Tag> selectedElements,
            Orientation orientation,
            string facadeId)
        {
            if (definition == null)
                throw new InvalidOperationException(
                    "Native build ingress has no selected building definition.");
            if (!Grid.IsValidCell(cell))
                throw new InvalidOperationException(
                    "Native build ingress received an invalid cell.");
            ToolPriority priority = ReadBuildingPriority();
            var proposal = new BuildProposal(
                Grid.WorldIdx[cell],
                new[] { cell },
                new BuildOrientation((int)orientation),
                definition.PrefabID,
                ElementIds(selectedElements),
                NormalizeFacade(facadeId),
                priority.PriorityClass,
                priority.PriorityValue);
            return new NativeProposal(
                NativeToolRegistrationIds.BuildProposal,
                NextCausalKey(NativeToolRegistrationIds.BuildProposal),
                BuildCodec.Encode(proposal));
        }

        private static NativeProposal CaptureUtilityBuild(
            BaseUtilityBuildTool tool,
            BuildingDef definition,
            IList<Tag> selectedElements,
            string facadeId)
        {
            if (tool == null || definition == null)
                throw new InvalidOperationException(
                    "Native utility build ingress has incomplete tool state.");
            int[] cells = UtilityPathCells(tool);
            ToolPriority priority = ReadBuildingPriority();
            var proposal = new BuildProposal(
                Grid.WorldIdx[cells[0]],
                cells,
                BuildOrientation.Neutral,
                definition.PrefabID,
                ElementIds(selectedElements),
                NormalizeFacade(facadeId),
                priority.PriorityClass,
                priority.PriorityValue,
                isUtilityPath: true);
            if (cells.Any(cell => !Grid.IsValidCell(cell)
                || Grid.WorldIdx[cell] != proposal.WorldId))
                throw new InvalidOperationException(
                    "Native utility build path crosses an invalid or different world cell.");
            return new NativeProposal(
                NativeToolRegistrationIds.BuildProposal,
                NextCausalKey(NativeToolRegistrationIds.BuildProposal),
                BuildCodec.Encode(proposal));
        }

        private static NativeProposal CaptureCopySettings(
            GameObject source,
            GameObject destination)
        {
            SyncTargetId sourceTarget = CaptureTarget(source, CommandScope.Building);
            SyncTargetId destinationTarget = CaptureTarget(
                destination,
                CommandScope.Building);
            var proposal = new CopySettingsProposal(sourceTarget, destinationTarget);
            return new NativeProposal(
                NativeToolRegistrationIds.CopySettingsProposal,
                NextCausalKey(NativeToolRegistrationIds.CopySettingsProposal),
                CopySettingsCodec.Encode(proposal));
        }

        private static NativeProposal CaptureMove(GameObject target, int cell)
        {
            if (!Grid.IsValidCell(cell))
                throw new InvalidOperationException(
                    "Native move ingress received an invalid destination cell.");
            var proposal = new MoveProposal(
                CaptureTarget(target, CommandScope.Entity),
                Grid.WorldIdx[cell],
                cell);
            return new NativeProposal(
                NativeToolRegistrationIds.MoveProposal,
                NextCausalKey(NativeToolRegistrationIds.MoveProposal),
                MoveCodec.Encode(proposal));
        }

        private static NativeProposal CaptureEntityPriority(
            GameObject target,
            PrioritySetting priority)
        {
            var proposal = new EntityPriorityProposal(
                CaptureTarget(target, CommandScope.Entity),
                ToToolPriority(priority));
            return new NativeProposal(
                NativeToolRegistrationIds.EntityPriorityProposal,
                NextCausalKey(NativeToolRegistrationIds.EntityPriorityProposal),
                PriorityCodec.Encode(proposal));
        }
    }
}
