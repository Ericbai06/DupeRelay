using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Tools;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeToolCommandPorts :
        IAttackToolNativePort,
        ICaptureToolNativePort,
        ICellDragToolNativePort,
        IDisconnectToolNativePort,
        IDigToolNativePort,
        IBuildingLifecycleNativePort,
        ICopySettingsNativePort,
        ICopySettingsPresentationPort,
        IMoveNativePort,
        IEntityPriorityNativePort
    {
        private readonly NativeTargetHandlePort _targets;
        private readonly ToolHarmonyIngressBindings _ingress;
        private readonly IHarmonyExecutionPermitIssuer _permits;

        public NativeToolCommandPorts(
            NativeTargetHandlePort targets,
            ToolHarmonyIngressBindings ingress,
            IHarmonyExecutionPermitIssuer permits)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
            _permits = permits ?? throw new ArgumentNullException(nameof(permits));
        }

        void IAttackToolNativePort.Apply(AreaToolCommit commit)
            => WithPriority(commit.Priority, () => AttackTool.MarkForAttack(
                ToVector2(commit.Min), ToVector2(commit.Max), true));

        void ICaptureToolNativePort.Apply(AreaToolCommit commit)
            => WithPriority(commit.Priority, () => CaptureTool.MarkForCapture(
                ToVector2(commit.Min), ToVector2(commit.Max), true));

        void ICellDragToolNativePort.Apply(CellDragCommit commit)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            DragTool tool = ResolveDragTool(commit.Kind);
            ApplyFilters(tool, commit.EnabledFilters);
            using IDisposable permit = _permits.PermitExecution(
                _ingress.CellDrag(commit.Kind),
                _ingress.CellDragNestedIngresses(commit.Kind));
            WithPriority(commit.Priority,
                () => tool.OnDragTool(commit.Cell, commit.DistanceFromOrigin));
        }

        void IDisconnectToolNativePort.Apply(DisconnectCommit commit)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            using IDisposable permit = _permits.PermitExecution(_ingress.Disconnect);
            DisconnectTool.Instance.OnDragComplete(
                ToVector3(commit.DownPosition), ToVector3(commit.UpPosition));
        }

        void IDigToolNativePort.Apply(DigCommit commit)
        {
            if (commit == null)
                throw new ArgumentNullException(nameof(commit));
            using IDisposable permit = _permits.PermitExecution(_ingress.Dig);
            GameObject diggable = DigTool.PlaceDig(commit.Cell, commit.AnimationDelay);
            diggable?.GetComponent<Prioritizable>()?.SetMasterPriority(ToPriority(commit.Priority));
        }

        void IBuildingLifecycleNativePort.Apply(
            BuildingLifecycleCommit commit,
            IResolvedSyncTarget target)
        {
            GameObject gameObject = _targets.Require(target);
            switch (commit.Action)
            {
                case BuildingLifecycleAction.QueueDeconstruction:
                {
                    Deconstructable deconstructable = gameObject
                        .GetComponent<Deconstructable>()
                        ?? throw new InvalidOperationException(
                            "Native target has no Deconstructable component.");
                    using (_permits.PermitExecution(
                        _ingress.BuildingLifecycle(commit.Action)))
                        deconstructable.QueueDeconstruction(true);
                    return;
                }
                case BuildingLifecycleAction.CancelDeconstruction:
                {
                    Deconstructable deconstructable = gameObject
                        .GetComponent<Deconstructable>()
                        ?? throw new InvalidOperationException(
                            "Native target has no Deconstructable component.");
                    using (_permits.PermitExecution(
                        _ingress.BuildingLifecycle(commit.Action)))
                        deconstructable.CancelDeconstruction();
                    return;
                }
                case BuildingLifecycleAction.CancelConstruction:
                    using (_permits.PermitExecution(
                        _ingress.BuildingLifecycle(commit.Action)))
                        gameObject.Trigger(2127324410);
                    return;
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        void ICopySettingsNativePort.Apply(
            CopySettingsCommit commit,
            IResolvedSyncTarget destination)
        {
            GameObject source = _targets.Require(commit.SourceTargetId);
            GameObject target = _targets.Require(destination);
            CopyBuildingSettings.ApplyCopy(
                target.GetComponent<KPrefabID>(),
                source,
                source.GetComponent<KPrefabID>(),
                source.GetComponent<CopyBuildingSettings>());
        }

        void ICopySettingsPresentationPort.Refresh(IResolvedSyncTarget destination)
            => Game.Instance.userMenu.Refresh(_targets.Require(destination));

        void IMoveNativePort.Apply(
            MoveCommit commit,
            IResolvedSyncTarget target,
            MoveNativeRoute route)
        {
            GameObject gameObject = _targets.Require(target);
            switch (route)
            {
                case MoveNativeRoute.Monitor:
                    MoveToLocationMonitor.Instance monitor = gameObject
                        .GetComponent<Navigator>()
                        ?.GetSMI<MoveToLocationMonitor.Instance>()
                        ?? throw new InvalidOperationException(
                            "Native move target has no active move monitor.");
                    monitor.MoveToLocation(commit.Cell);
                    return;
                case MoveNativeRoute.Movable:
                    Movable movable = gameObject.GetComponent<Movable>()
                        ?? throw new InvalidOperationException(
                            "Native move target has no Movable component.");
                    movable.MoveToLocation(commit.Cell);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(route));
            }
        }

        void IEntityPriorityNativePort.Apply(
            EntityPriorityCommit commit,
            IResolvedSyncTarget target)
        {
            Prioritizable prioritizable = _targets.Require(target)
                .GetComponent<Prioritizable>()
                ?? throw new InvalidOperationException(
                    "Native priority target has no Prioritizable component.");
            prioritizable.SetMasterPriority(ToPriority(commit.Priority));
        }

        private static DragTool ResolveDragTool(CellDragToolKind kind)
            => kind switch
            {
                CellDragToolKind.Cancel => CancelTool.Instance,
                CellDragToolKind.Clear => ClearTool.Instance,
                CellDragToolKind.Deconstruct => DeconstructTool.Instance,
                CellDragToolKind.Disinfect => DisinfectTool.Instance,
                CellDragToolKind.EmptyPipe => EmptyPipeTool.Instance,
                CellDragToolKind.Harvest => HarvestTool.Instance,
                CellDragToolKind.Mop => MopTool.Instance,
                CellDragToolKind.Prioritize => PrioritizeTool.Instance,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };

        private static void ApplyFilters(
            DragTool tool,
            IReadOnlyList<string> enabledFilters)
        {
            if (tool is not FilteredDragTool filtered)
                return;
            var enabled = new HashSet<string>(enabledFilters, StringComparer.Ordinal);
            foreach (var filter in filtered.currentFilters)
                filter.state = enabled.Contains(filter.name)
                    ? ToolParameterMenu.ToggleState.On
                    : ToolParameterMenu.ToggleState.Off;
        }

        private static void WithPriority(ToolPriority priority, System.Action action)
        {
            PriorityScreen screen = ToolMenu.Instance?.PriorityScreen
                ?? throw new InvalidOperationException("Native PriorityScreen is unavailable.");
            Traverse field = Traverse.Create(screen).Field("lastSelectedPriority");
            PrioritySetting previous = field.GetValue<PrioritySetting>();
            field.SetValue(ToPriority(priority));
            try { action(); }
            finally { field.SetValue(previous); }
        }

        private static PrioritySetting ToPriority(ToolPriority priority)
            => new((PriorityScreen.PriorityClass)priority.PriorityClass, priority.PriorityValue);

        private static Vector2 ToVector2(WorldPosition value) => new(value.X, value.Y);
        private static Vector3 ToVector3(WorldPosition value) => new(value.X, value.Y, value.Z);
    }
}
