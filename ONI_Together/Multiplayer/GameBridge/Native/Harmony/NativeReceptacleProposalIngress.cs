using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.World;
using Shared;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeReceptacleProposalIngress
    {
        private static readonly WorldProposalCodec<BuildingConfigurationProposal> Codec = new();
        private sealed class PresentationState { internal bool Dirty; }
        private static readonly ConditionalWeakTable<SingleEntityReceptacle, PresentationState> Presentation = new();
        private static readonly MethodInfo RefreshState = AccessTools.Method(typeof(ReceptacleSideScreen), "UpdateState", new[] { typeof(object) });
        [ThreadStatic] private static EffectScope _effect;
        private sealed class EffectScope
        {
            internal readonly SingleEntityReceptacle Target;
            internal readonly bool Allowed;
            internal readonly EffectScope Previous;
            internal EffectScope(SingleEntityReceptacle target, bool allowed, EffectScope previous)
            { Target = target; Allowed = allowed; Previous = previous; }
        }

        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            InstallProposal(harmony, catalog.Get("world.config.receptacle-order"), nameof(CreateOrderPrefix));
            InstallProposal(harmony, catalog.Get("world.config.plantable-order"), nameof(PlantableOrderPrefix));
            InstallProposal(harmony, catalog.Get("world.config.receptacle-cancel"), nameof(CancelPrefix));
            InstallNativeEffect(harmony, catalog.Get("receptacle.spawn"));
            InstallNativeEffect(harmony, catalog.Get("receptacle.cleanup"));
            InstallNativeEffect(harmony, catalog.Get("receptacle.occupant-destroyed"));
            InstallNativeEffect(harmony, catalog.Get("plantable.copy-settings"));
            InstallNativeEffect(harmony, catalog.Get("plantable.valid-changed"));
            MethodInfo ui = catalog.Get("planter.ui-subspecies-request");
            ValidateUi(ui, PatchProcessor.GetOriginalInstructions(ui));
            harmony.Patch(ui, transpiler: Method(nameof(IsolateUiSubspeciesWrite)));
            MethodInfo validity = catalog.Get("receptacle.ui-validity");
            ValidateUiValidity(validity, PatchProcessor.GetOriginalInstructions(validity));
            harmony.Patch(validity, transpiler: Method(nameof(IsolateUiValidityCancellation)));
            MethodInfo render = catalog.Get("receptacle.ui-render");
            ValidateRender(render, PatchProcessor.GetOriginalInstructions(render));
            harmony.Patch(render, postfix: Method(nameof(PresentationRenderPostfix)));
        }

        private static void InstallNativeEffect(HarmonyLib.Harmony harmony, MethodInfo target)
        {
            ValidateEffects(target, PatchProcessor.GetOriginalInstructions(target));
            harmony.Patch(target, prefix: Method(nameof(NativeEffectPrefix)), finalizer: Method(nameof(NativeEffectFinalizer)));
        }

        private static HarmonyMethod Method(string name) => new(AccessTools.Method(typeof(NativeReceptacleProposalIngress), name));
        private static void InstallProposal(HarmonyLib.Harmony harmony, MethodInfo target, string prefix)
        {
            ValidateProposal(target, PatchProcessor.GetOriginalInstructions(target));
            harmony.Patch(target, prefix: Method(prefix), postfix: Method(nameof(MarkPresentationDirty)));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, target,
                AccessTools.Method(typeof(NativeReceptacleProposalIngress), prefix));
        }

        internal static void ValidateProposal(MethodBase target, IEnumerable<CodeInstruction> body)
        {
            var code = body.ToArray();
            bool order = target.Name == nameof(SingleEntityReceptacle.CreateOrder);
            if (target.IsStatic || target is not MethodInfo method || method.ReturnType != typeof(void)
                || (target.DeclaringType != typeof(SingleEntityReceptacle) && target.DeclaringType != typeof(PlantablePlot))
                || (!order && target.Name != nameof(SingleEntityReceptacle.CancelActiveRequest))
                || (order ? target.GetParameters().Length != 2 || target.GetParameters().Any(p => p.ParameterType != typeof(Tag))
                    : target.GetParameters().Length != 0))
                throw new InvalidOperationException("Native receptacle proposal signature changed.");
            if (target.DeclaringType == typeof(PlantablePlot))
            {
                RequireCalls(code, "SetPreview", 2);
                RequireCalls(code, "get_ValidPlant", 1);
                RequireCalls(code, "CreateOrder", 1);
            }
            else
            {
                foreach (string name in new[] { "requestedEntityTag", "requestedEntityAdditionalFilterTag" })
                    if (code.Count(i => i.opcode == OpCodes.Stfld && i.operand is FieldInfo f && f.Name == name && f.DeclaringType == typeof(SingleEntityReceptacle)) != 1)
                        throw new InvalidOperationException("Native receptacle request field writes changed.");
                RequireCalls(code, order ? "CreateFetchChore" : "Cancel", 1);
            }
        }
        internal static void ValidateEffects(MethodBase target, IEnumerable<CodeInstruction> body)
        {
            if (target.IsStatic || target is not MethodInfo method || method.ReturnType != typeof(void))
                throw new InvalidOperationException("Native receptacle effect signature changed.");
            var code = body.ToArray();
            if (target.DeclaringType == typeof(SingleEntityReceptacle) && target.Name is "OnSpawn" or "OnOccupantDestroyed"
                || target.DeclaringType == typeof(PlantablePlot) && target.Name == "OnCopySettings")
                RequireCalls(code, "CreateOrder", 1);
            else if (target.DeclaringType == typeof(SingleEntityReceptacle) && target.Name == "OnCleanUp"
                || target.DeclaringType == typeof(PlantablePlot) && target.Name == "OnValidChanged")
                RequireCalls(code, "CancelActiveRequest", 1);
            else throw new InvalidOperationException("Unexpected receptacle effect owner.");
        }
        private static void RequireCalls(IEnumerable<CodeInstruction> code, string name, int count)
        {
            if (code.Count(i => i.operand is MethodInfo m && m.Name == name) != count)
                throw new InvalidOperationException("Native receptacle body call changed: " + name);
        }

        internal static void NativeEffectPrefix(SingleEntityReceptacle __instance, MethodBase __originalMethod, out object __state)
        {
            bool allowed = !CanonicalSessionWindow.IsOpen || __originalMethod.Name is "OnSpawn" or "OnCleanUp"
                || NativeHarmonyBootstrap.IsExecutingCanonicalTick;
            if (__originalMethod.Name == "OnCopySettings"
                && NativeHarmonyBootstrap.TryGetWorldIngressBindings(out _, out HarmonySyncBridge bridge))
                allowed |= bridge.IsExecutingRegistration(new RegistryId(ToolContractIds.CopySettingsCommit));
            var scope = new EffectScope(__instance, allowed, _effect);
            __state = scope;
            _effect = scope;
        }
        internal static Exception NativeEffectFinalizer(Exception __exception, object __state)
        {
            if (__state is EffectScope scope)
            {
                if (!ReferenceEquals(_effect, scope)) throw new InvalidOperationException("Receptacle native effect scope exited out of order.");
                _effect = scope.Previous;
            }
            return __exception;
        }

        internal static bool CreateOrderPrefix(SingleEntityReceptacle __instance, Tag __0, Tag __1)
            => Enter(__instance, "world.config.receptacle-order", __0, __1, false);
        internal static bool PlantableOrderPrefix(PlantablePlot __instance, Tag __0, Tag __1)
            => Enter(__instance, "world.config.plantable-order", __0, __1, false);
        internal static bool CancelPrefix(SingleEntityReceptacle __instance)
            => Enter(__instance, "world.config.receptacle-cancel", Tag.Invalid, Tag.Invalid, true);

        private static bool Enter(SingleEntityReceptacle target, string id, Tag seed, Tag filter, bool cancel)
        {
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge)) return true;
            // Exact command authority takes precedence over local eligibility and
            // over native callback scopes. The outer plot consumes the root; its
            // base and synchronous validity cancellation are declared effects.
            if (bridge.HasExecutionPermitForIngress("world.config.plantable-order")
                || bridge.HasExecutionPermitForIngress("world.config.receptacle-order")
                || bridge.HasExecutionPermitForIngress("world.config.receptacle-cancel"))
                return bridge.Enter(bindings.Require(id), () => Capture(target, seed, filter, cancel)) == HarmonyCallDisposition.RunOriginal;
            if (_effect != null && ReferenceEquals(_effect.Target, target)) return _effect.Allowed;
            return bridge.Enter(bindings.Require(id), () => Capture(target, seed, filter, cancel)) == HarmonyCallDisposition.RunOriginal;
        }
        private static NativeProposal Capture(SingleEntityReceptacle receptacle, Tag seed, Tag filter, bool cancel)
        {
            if (receptacle == null || !NativeWorldProposalTargetCapture.TryCapture(receptacle.gameObject, CommandScope.Building, out SyncTargetId target))
                throw new InvalidOperationException("Native planting target is unavailable.");
            var proposal = new BuildingConfigurationProposal(target, Grid.PosToCell(receptacle.gameObject),
                NetworkingHash.ForConfigKey(cancel ? "ReceptacleCancelRequest" : "ReceptacleOrder"),
                cancel ? BuildingConfigurationKind.Boolean : BuildingConfigurationKind.String, 0,
                cancel ? 1f : 0f, cancel ? "" : seed.Name,
                cancel || !filter.IsValid || filter == GameTags.Empty ? "" : filter.Name, null);
            return new NativeProposal(WorldContractIds.BuildingConfigProposal,
                NativeProposalCausalKeys.Next(WorldContractIds.BuildingConfigProposal), Codec.Encode(proposal));
        }

        internal static void MarkPresentationDirty(SingleEntityReceptacle __instance, bool __runOriginal)
        {
            if (__runOriginal && CanonicalSessionWindow.IsOpen && !ReferenceEquals(__instance, null))
                Presentation.GetValue(__instance, _ => new PresentationState()).Dirty = true;
        }
        internal static void ValidateRender(MethodBase target, IEnumerable<CodeInstruction> body)
        {
            if (target.DeclaringType != typeof(ReceptacleSideScreen) || target.Name != "Render1000ms"
                || target.IsStatic || target.GetParameters().Length != 1 || target.GetParameters()[0].ParameterType != typeof(float)
                || target is not MethodInfo method || method.ReturnType != typeof(void)
                || RefreshState == null || !RefreshState.IsVirtual || RefreshState.ReturnType != typeof(void))
                throw new InvalidOperationException("Native receptacle presentation boundary changed.");
            RequireCalls(body, "CheckAmountsAndUpdate", 1);
        }
        internal static void PresentationRenderPostfix(ReceptacleSideScreen __instance, SingleEntityReceptacle ___targetReceptacle)
        {
            if (!CanonicalSessionWindow.IsOpen || __instance == null || !__instance.gameObject.activeInHierarchy
                || ___targetReceptacle == null || !Presentation.TryGetValue(___targetReceptacle, out PresentationState state) || !state.Dirty) return;
            try
            {
                RefreshState.Invoke(__instance, new object[] { null });
                state.Dirty = false;
            }
            catch (Exception failure)
            {
                Diagnostics.ProductionLog.WarnEverySeconds("receptacle.presentation", 5.0,
                    () => "Planting display refresh deferred: " + failure.Message);
            }
        }

        internal static void ValidateUiValidity(MethodBase target, IEnumerable<CodeInstruction> body)
        {
            if (target.DeclaringType != typeof(ReceptacleSideScreen) || target.Name != "OnOccupantValidChanged"
                || target.IsStatic || target is not MethodInfo method || method.ReturnType != typeof(void)
                || target.GetParameters().Length != 1 || target.GetParameters()[0].ParameterType != typeof(object)
                || body.Count(IsUiCancel) != 1)
                throw new InvalidOperationException("Native receptacle UI validity cancellation changed.");
        }
        private static bool IsUiCancel(CodeInstruction instruction)
            => (instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt)
                && instruction.operand is MethodInfo method && method.DeclaringType == typeof(SingleEntityReceptacle)
                && method.Name == nameof(SingleEntityReceptacle.CancelActiveRequest);
        internal static IEnumerable<CodeInstruction> IsolateUiValidityCancellation(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var code = instructions.ToArray();
            ValidateUiValidity(__originalMethod, code);
            foreach (CodeInstruction instruction in code)
            {
                if (IsUiCancel(instruction)) { instruction.opcode = OpCodes.Call; instruction.operand = AccessTools.Method(typeof(NativeReceptacleProposalIngress), nameof(CancelUiInvalidSelection)); }
                yield return instruction;
            }
        }
        internal static void CancelUiInvalidSelection(SingleEntityReceptacle receptacle)
        {
            // The same native plot event also reaches the open local side screen.
            // Its selected toggle/inventory test is presentation state and must
            // not cancel the confirmed request inside an allowed native scope.
            if (!CanonicalSessionWindow.IsOpen) receptacle.CancelActiveRequest();
        }

        internal static void ValidateUi(MethodBase target, IEnumerable<CodeInstruction> body)
        {
            if (target.DeclaringType != typeof(PlanterSideScreen) || target.Name != "LoadTargetSubSpeciesRequest"
                || target.IsStatic || target.GetParameters().Length != 0
                || target is not MethodInfo method || method.ReturnType != typeof(void)
                || body.Count(IsUiWrite) != 1)
                throw new InvalidOperationException("Native planter UI subspecies request write changed.");
        }
        private static bool IsUiWrite(CodeInstruction instruction)
            => instruction.opcode == OpCodes.Stfld && instruction.operand is FieldInfo field
                && field.DeclaringType == typeof(SingleEntityReceptacle)
                && field.Name == nameof(SingleEntityReceptacle.requestedEntityAdditionalFilterTag) && field.FieldType == typeof(Tag);
        internal static IEnumerable<CodeInstruction> IsolateUiSubspeciesWrite(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var code = instructions.ToArray();
            ValidateUi(__originalMethod, code);
            foreach (CodeInstruction instruction in code)
            {
                if (IsUiWrite(instruction)) { instruction.opcode = OpCodes.Call; instruction.operand = AccessTools.Method(typeof(NativeReceptacleProposalIngress), nameof(SetUiSubspeciesRequest)); }
                yield return instruction;
            }
        }
        internal static void SetUiSubspeciesRequest(SingleEntityReceptacle receptacle, Tag value)
        {
            // Only this UI store is replaced. CreateOrder/deserialize continue to
            // write the native serialized filter, while local selection remains
            // in PlanterSideScreen's own dictionary until a confirmed order.
            if (!CanonicalSessionWindow.IsOpen) receptacle.requestedEntityAdditionalFilterTag = value;
        }
    }
}
