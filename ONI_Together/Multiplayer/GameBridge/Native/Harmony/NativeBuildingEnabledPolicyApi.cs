using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using Shared;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    // Optional exact control API. Submission is not completion of duplicant work.
    public static class NativeBuildingEnabledPolicyApi
    {
        public static int ApiVersion => 1;
        internal const string MenuClick = "building-enabled.click.v1";
        internal const string AbsoluteEnabled = "building-enabled.absolute.v1";
        private static readonly WorldProposalCodec<BuildingConfigurationProposal> Codec = new();
        private static readonly MethodInfo Menu = AccessTools.Method(typeof(BuildingEnabledButton), "OnMenuToggle", Type.EmptyTypes);
        private static readonly FieldInfo Index = AccessTools.Field(typeof(BuildingEnabledButton), "ToggleIdx");
        private static readonly FieldInfo Toggle = AccessTools.Field(typeof(BuildingEnabledButton), "Toggleable");
        [ThreadStatic] private static BuildingEnabledButton _restoreTarget;

        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            MethodInfo menu = catalog.Get("world.config.queue-toggle");
            Validate(menu, PatchProcessor.GetOriginalInstructions(menu), false);
            MethodInfo prefix = AccessTools.Method(typeof(NativeBuildingEnabledPolicyApi), nameof(MenuPrefix));
            harmony.Patch(menu, prefix: new HarmonyMethod(prefix));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, menu, prefix);
            MethodInfo spawn = AccessTools.DeclaredMethod(typeof(BuildingEnabledButton), "OnSpawn", Type.EmptyTypes);
            if (spawn == null || !spawn.Equals(catalog.Get("building-enabled.spawn")))
                throw new InvalidOperationException("Building spawn target differs from its exact catalog descriptor.");
            Validate(spawn, PatchProcessor.GetOriginalInstructions(spawn), true);
            harmony.Patch(spawn, transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeBuildingEnabledPolicyApi), nameof(IsolateRestore))));
        }

        internal static bool MenuPrefix(BuildingEnabledButton __instance)
        {
            if (ReferenceEquals(_restoreTarget, __instance) && __instance != null) return true;
            if (NativeHarmonyBootstrap.TerminalWorldBlocksSimulation()) return false;
            if (!CanonicalSessionWindow.IsOpen) return true;
            if (NativeWorldReloadWindow.IsOpen || !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge)) return false;
            return bridge.Enter(bindings.Require("world.config.queue-toggle"),
                () => Capture(__instance, MenuClick, false)) == HarmonyCallDisposition.RunOriginal;
        }

        public static bool DispatchAbsolute(BuildingEnabledButton control, bool enabled)
        {
            if (NativeHarmonyBootstrap.TerminalWorldBlocksSimulation()) throw new InvalidOperationException("The loaded multiplayer world is terminal.");
            if (!CanonicalSessionWindow.IsOpen) return false;
            if (NativeWorldReloadWindow.IsOpen || NativeHarmonyBootstrap.IsExecutingCanonicalTick
                || !NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge))
                throw new InvalidOperationException("Canonical building control is not ready for a player request.");
            bool captured = false;
            HarmonyCallDisposition disposition = bridge.EnterStrict(bindings.Require("world.config.queue-toggle"), () =>
            {
                NativeProposal proposal = Capture(control, AbsoluteEnabled, enabled); captured = true; return proposal;
            });
            if (!captured || disposition != HarmonyCallDisposition.SkipOriginal)
                throw new InvalidOperationException("The building request did not enter the canonical proposal route.");
            return true;
        }

        private static NativeProposal Capture(BuildingEnabledButton control, string action, bool enabled)
        {
            SyncTargetId target = null;
            string rejected = null;
            // Keep the original short-circuit order, including its single capture attempt.
            if (control == null) rejected = "control_null";
            else if (control.GetComponent<EntityPreview>() != null) rejected = "entity_preview";
            else if (DebugHandler.InstantBuildMode) rejected = "instant_build";
            else if (!NativeWorldProposalTargetCapture.TryCapture(control.gameObject, CommandScope.Building, out target)) rejected = "no_exact_handle";
            if (rejected != null)
            {
#if DEBUG
                ReportRejectedCapture(control, rejected);
#endif
                throw new InvalidOperationException("Building enabled intent has no exact normal live target.");
            }
            var proposal = new BuildingConfigurationProposal(target, Grid.PosToCell(control.gameObject),
                NetworkingHash.ForConfigKey("QueueToggleable"), BuildingConfigurationKind.Boolean,
                ReadIndex(control), enabled ? 1f : 0f, string.Empty, action, null);
            RequireSupported(control.gameObject, proposal);
            return new NativeProposal(WorldContractIds.BuildingConfigProposal,
                NativeProposalCausalKeys.Next(WorldContractIds.BuildingConfigProposal), Codec.Encode(proposal));
        }

#if DEBUG
        private static void ReportRejectedCapture(BuildingEnabledButton control, string reason)
        {
            // One bounded record per rejected request. Observation must never replace the rejection.
            try
            {
                string details;
                try { details = NativeWorldProposalTargetCapture.DescribeCaptureForDiagnostics(control == null ? null : control.gameObject); }
                catch (Exception error) { details = "unavailable=" + error.GetType().Name; }
                string line = "[building-enabled-target] reason=" + reason + ";executingCanonical="
                    + NativeHarmonyBootstrap.IsExecutingCanonicalTick + ";" + details;
                if (line.Length > 4096) line = line.Substring(0, 4064) + ";diagnosticTruncated=true";
                Diagnostics.ProductionLog.LogWarning(line);
            }
            catch { /* Native rejection is authoritative even when diagnostic output fails. */ }
        }
#endif

        internal static void RequireSupported(GameObject target, BuildingConfigurationProposal proposal)
        {
            RequireShape(proposal.Kind, proposal.NumberValue, proposal.TextValue, proposal.SecondaryTextValue, proposal.ReferenceTarget);
            if (proposal.Cell != Grid.PosToCell(target)) throw new InvalidOperationException("Building control cell changed.");
            BuildingEnabledButton button = RequireButton(target);
            if (proposal.SliderIndex != ReadIndex(button)) throw new InvalidOperationException("Building toggle handler index does not match its exact native button.");
            _ = ReadToggle(button).IsToggleQueued(proposal.SliderIndex);
        }

        internal static bool ShouldInvokeMenu(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireShape(commit.Kind, commit.NumberValue, commit.TextValue, commit.SecondaryTextValue, commit.ReferenceTarget);
            if (commit.Cell != Grid.PosToCell(target)) throw new InvalidOperationException("Building control cell changed.");
            BuildingEnabledButton button = RequireButton(target);
            int index = ReadIndex(button);
            if (commit.SliderIndex != index) throw new InvalidOperationException("Building command changed its native handler index.");
            bool queued = ReadToggle(button).IsToggleQueued(index);
            return commit.SecondaryTextValue == MenuClick
                || commit.SecondaryTextValue == AbsoluteEnabled && (queued ? !button.IsEnabled : button.IsEnabled) != (commit.NumberValue == 1f)
                || commit.SecondaryTextValue == string.Empty && queued != (commit.NumberValue == 1f);
        }
        internal static void Apply(GameObject target, BuildingConfigurationCommit commit)
        {
            if (ShouldInvokeMenu(target, commit)) InvokeMenu(RequireButton(target));
        }
        private static void RequireShape(BuildingConfigurationKind kind, float number, string text, string action, SyncTargetId reference)
        {
            if (kind != BuildingConfigurationKind.Boolean || (number != 0f && number != 1f) || text != string.Empty || reference != null
                || action != string.Empty && action != AbsoluteEnabled && action != MenuClick || action == MenuClick && number != 0f)
                throw new InvalidOperationException("Building enabled configuration fields are incompatible.");
        }
        private static BuildingEnabledButton RequireButton(GameObject target)
            => target.GetComponent<BuildingEnabledButton>() ?? throw new InvalidOperationException("Building target has no enabled button.");
        private static int ReadIndex(BuildingEnabledButton button)
        {
            int index = Index != null ? (int)Index.GetValue(button) : throw new InvalidOperationException("Native enabled button index is unavailable.");
            Toggleable toggle = ReadToggle(button);
            var targets = AccessTools.Field(typeof(Toggleable), "targets")?.GetValue(toggle) as List<KeyValuePair<IToggleHandler, Chore>>;
            if (targets == null || index < 0 || index >= targets.Count || !ReferenceEquals(targets[index].Key, button)
                || !ReferenceEquals(toggle, button.GetComponent<Toggleable>()))
                throw new InvalidOperationException("Native toggle index does not identify this exact button handler.");
            return index;
        }
        private static Toggleable ReadToggle(BuildingEnabledButton button)
            => Toggle?.GetValue(button) as Toggleable ?? throw new InvalidOperationException("Native enabled button has no Toggleable.");
        private static void InvokeMenu(BuildingEnabledButton button)
        {
            try { Menu.Invoke(button, null); }
            catch (TargetInvocationException failure) when (failure.InnerException != null)
            { ExceptionDispatchInfo.Capture(failure.InnerException).Throw(); throw; }
        }
        internal static void RestoreQueuedToggle(BuildingEnabledButton button)
        {
            BuildingEnabledButton previous = _restoreTarget; _restoreTarget = button;
            try { InvokeMenu(button); } finally { _restoreTarget = previous; }
        }
        internal static IEnumerable<CodeInstruction> IsolateRestore(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var body = instructions.ToList(); Validate(__originalMethod, body, true);
            MethodInfo replacement = AccessTools.Method(typeof(NativeBuildingEnabledPolicyApi), nameof(RestoreQueuedToggle));
            foreach (var instruction in body)
            {
                if (!instruction.Calls(Menu)) { yield return instruction; continue; }
                var rewritten = new CodeInstruction(OpCodes.Call, replacement);
                rewritten.labels.AddRange(instruction.labels); rewritten.blocks.AddRange(instruction.blocks); yield return rewritten;
            }
        }
        private static void Validate(MethodBase method, IEnumerable<CodeInstruction> instructions, bool spawn)
        {
            if (method.DeclaringType != typeof(BuildingEnabledButton) || !method.IsPrivate && !spawn || method.IsStatic
                || method.GetParameters().Length != 0 || method is not MethodInfo info || info.ReturnType != typeof(void)
                || method.Name != (spawn ? "OnSpawn" : "OnMenuToggle") || Menu == null || Index == null || Toggle == null)
                throw new InvalidOperationException("Native enabled button method shape changed.");
            var body = instructions.ToArray();
            int count = body.Count(i => i.operand is MethodInfo call && call.DeclaringType == (spawn ? typeof(BuildingEnabledButton) : typeof(Toggleable))
                && call.Name == (spawn ? "OnMenuToggle" : nameof(Toggleable.Toggle)));
            if (count != 1 || !spawn && body.Count(i => i.operand is FieldInfo field && field.Name == "queuedToggle" && i.opcode == OpCodes.Stfld) != 2)
                throw new InvalidOperationException("Native enabled button exact mutation/callsite changed.");
        }
    }
}
