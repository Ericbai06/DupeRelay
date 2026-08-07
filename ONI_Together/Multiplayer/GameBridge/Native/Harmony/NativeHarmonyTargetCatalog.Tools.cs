using System;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyTargetCatalog
    {
        partial void RegisterToolTargets()
        {
            Register("tool.attack", Signature<AttackTool>(
                nameof(AttackTool.OnDragComplete), typeof(void), false,
                typeof(Vector3), typeof(Vector3)));
            Register("tool.capture", Signature<CaptureTool>(
                nameof(CaptureTool.OnDragComplete), typeof(void), false,
                typeof(Vector3), typeof(Vector3)));
            Register("tool.build", Signature<BuildTool>(
                nameof(BuildTool.TryBuild), typeof(void), false, typeof(int)));
            Register("tool.utility-build", Signature<BaseUtilityBuildTool>(
                nameof(BaseUtilityBuildTool.BuildPath), typeof(void), false));
            RegisterDragTool<CancelTool>("tool.cancel");
            RegisterDragTool<ClearTool>("tool.clear");
            RegisterDragTool<DeconstructTool>("tool.deconstruct");
            RegisterDragTool<DisinfectTool>("tool.disinfect");
            RegisterDragTool<EmptyPipeTool>("tool.empty-pipe");
            RegisterDragTool<HarvestTool>("tool.harvest");
            RegisterDragTool<MopTool>("tool.mop");
            RegisterDragTool<PrioritizeTool>("tool.prioritize");
            Register("tool.copy-settings", Signature<CopySettingsTool>(
                nameof(CopySettingsTool.OnDragTool), typeof(void), false,
                typeof(int), typeof(int)));
            Register("tool.disconnect", Signature<DisconnectTool>(
                nameof(DisconnectTool.OnDragComplete), typeof(void), false,
                typeof(Vector3), typeof(Vector3)));
            Register("tool.dig", Signature<DigTool>(
                nameof(DigTool.PlaceDig), typeof(GameObject), true,
                typeof(int), typeof(int)));
            Register("building.queue-deconstruction", Signature<Deconstructable>(
                nameof(Deconstructable.QueueDeconstruction), typeof(void), false,
                typeof(bool)).WithParameterNames("userTriggered"));
            Register("building.cancel-deconstruction", Signature<Deconstructable>(
                nameof(Deconstructable.CancelDeconstruction), typeof(void), false));
            Register("building.cancel-construction", Signature<Constructable>(
                "OnCancel", typeof(void), false, typeof(object))
                .WithParameterNames("_"));
            Register("tool.move", Signature<MoveToLocationTool>(
                "SetMoveToLocation", typeof(void), false, typeof(int)));
            Register("tool.entity-priority", Signature<UserMenuScreen>(
                "OnPriorityClicked", typeof(void), false, typeof(PrioritySetting)));
        }

        private void RegisterDragTool<TTool>(string targetId)
            where TTool : DragTool
            => Register(targetId, Signature<TTool>(
                nameof(DragTool.OnDragTool), typeof(void), false,
                typeof(int), typeof(int)));
    }
}
