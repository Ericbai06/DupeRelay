using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.World;
using Shared;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeUprootProposalIngress
    {
        internal const string MarkTarget = "world.config.uproot";
        internal const string CancelTarget = "world.config.uproot-cancel";
        internal const string MarkConfiguration = "UprootPlant";
        internal const string CancelConfiguration = "CancelUprootPlant";
        private static readonly WorldProposalCodec<BuildingConfigurationProposal> Codec = new();
        private static readonly MethodInfo MarkMethod = AccessTools.Method(typeof(Uprootable), nameof(Uprootable.MarkForUproot), new[] { typeof(bool) });
        private static readonly MethodInfo CancelMethod = AccessTools.Method(typeof(Uprootable), "OnClickCancelUproot", Type.EmptyTypes);
        [ThreadStatic] private static Uprootable _nativeEffectTarget;

        internal static void Install(HarmonyLib.Harmony harmony, NativeHarmonyTargetCatalog catalog)
        {
            InstallProposal(harmony, catalog.Get(MarkTarget), nameof(MarkPrefix));
            InstallProposal(harmony, catalog.Get(CancelTarget), nameof(CancelPrefix));
            foreach (string id in new[] { "uproot.spawn", "constructable.place-diggables" })
            {
                MethodInfo target = catalog.Get(id);
                ValidateNativeEffect(target, PatchProcessor.GetOriginalInstructions(target));
                harmony.Patch(target,
                    prefix: id == "constructable.place-diggables"
                        ? new HarmonyMethod(AccessTools.Method(typeof(NativeUprootProposalIngress), nameof(ConstructionEffectPrefix))) : null,
                    transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeUprootProposalIngress), nameof(IsolateNativeMark))));
            }
        }

        private static void InstallProposal(HarmonyLib.Harmony harmony, MethodInfo target, string prefix)
        {
            ValidateProposal(target, PatchProcessor.GetOriginalInstructions(target));
            MethodInfo method = AccessTools.Method(typeof(NativeUprootProposalIngress), prefix);
            harmony.Patch(target, prefix: new HarmonyMethod(method));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, target, method);
        }

        internal static bool MarkPrefix(Uprootable __instance, bool __0)
        {
            if (ReferenceEquals(_nativeEffectTarget, __instance) && __instance != null)
                return true;
            return Enter(__instance, false, __0);
        }

        internal static bool CancelPrefix(Uprootable __instance)
            => Enter(__instance, true, true);

        private static bool Enter(Uprootable target, bool cancel, bool instantOnDebug)
        {
            if (!NativeHarmonyBootstrap.TryGetWorldIngressBindings(out var bindings, out HarmonySyncBridge bridge))
                return true;
            return bridge.Enter(bindings.Require(cancel ? CancelTarget : MarkTarget),
                () => Capture(target, cancel, instantOnDebug)) == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal Capture(Uprootable uprootable, bool cancel, bool instantOnDebug)
        {
            if (uprootable == null || !NativeWorldProposalTargetCapture.TryCapture(uprootable.gameObject, CommandScope.Building, out SyncTargetId target))
                throw new InvalidOperationException("Native uproot intent has no exact live target.");
            var proposal = new BuildingConfigurationProposal(target, Grid.PosToCell(uprootable.gameObject),
                NetworkingHash.ForConfigKey(cancel ? CancelConfiguration : MarkConfiguration),
                BuildingConfigurationKind.Boolean, cancel || instantOnDebug ? 0 : 1, 1f, "", "", null);
            RequireSupported(uprootable.gameObject, proposal);
            return new NativeProposal(WorldContractIds.BuildingConfigProposal,
                NativeProposalCausalKeys.Next(WorldContractIds.BuildingConfigProposal), Codec.Encode(proposal));
        }

        internal static bool IsConfiguration(int id)
            => id == NetworkingHash.ForConfigKey(MarkConfiguration) || id == NetworkingHash.ForConfigKey(CancelConfiguration);

        internal static string ExecutionTarget(int id)
            => id == NetworkingHash.ForConfigKey(MarkConfiguration) ? MarkTarget
                : id == NetworkingHash.ForConfigKey(CancelConfiguration) ? CancelTarget
                : throw new InvalidOperationException("Unknown native uproot configuration.");

        internal static void RequireSupported(GameObject target, BuildingConfigurationProposal proposal)
            => RequireSupported(target, proposal.Cell, proposal.ConfigurationId, proposal.Kind, proposal.SliderIndex,
                proposal.NumberValue, proposal.TextValue, proposal.SecondaryTextValue, proposal.ReferenceTarget);

        private static Uprootable RequireSupported(GameObject target, int cell, int id, BuildingConfigurationKind kind,
            int slider, float number, string text, string secondary, SyncTargetId reference)
        {
            Uprootable uprootable = target?.GetComponent<Uprootable>();
            bool cancel = id == NetworkingHash.ForConfigKey(CancelConfiguration);
            if (uprootable == null || target.GetComponent<EntityPreview>() != null || !uprootable.CanUproot()
                || Grid.PosToCell(target) != cell || DebugHandler.InstantBuildMode || !IsConfiguration(id)
                || kind != BuildingConfigurationKind.Boolean || number != 1f || slider < 0 || slider > (cancel ? 0 : 1)
                || !string.IsNullOrEmpty(text) || !string.IsNullOrEmpty(secondary) || reference != null)
                throw new InvalidOperationException("Unsupported native uproot target or exact intent fields.");
            return uprootable;
        }

        internal static void Apply(GameObject target, BuildingConfigurationCommit commit)
        {
            Uprootable uprootable = RequireSupported(target, commit.Cell, commit.ConfigurationId, commit.Kind,
                commit.SliderIndex, commit.NumberValue, commit.TextValue, commit.SecondaryTextValue, commit.ReferenceTarget);
            if (commit.ConfigurationId == NetworkingHash.ForConfigKey(MarkConfiguration))
                uprootable.MarkForUproot(commit.SliderIndex == 0);
            else
                CancelMethod.Invoke(uprootable, null);
        }

        // Only verified native callsites enter this scope. It grants one
        // receiver permission, not arbitrary player calls during a sim tick.
        internal static void RunNativeMark(Uprootable target, bool instantOnDebug)
        {
            if (target == null || target.gameObject.GetComponent<EntityPreview>() != null) return;
            Uprootable prior = _nativeEffectTarget;
            try
            {
                _nativeEffectTarget = target;
                target.MarkForUproot(instantOnDebug);
            }
            finally { _nativeEffectTarget = prior; }
        }

        internal static void RunConstructionMark(Uprootable target, bool instantOnDebug, Constructable owner)
        {
            if (owner == null || owner.gameObject.GetComponent<EntityPreview>() != null) return;
            RunNativeMark(target, instantOnDebug);
        }

        // PlaceDiggables also writes the chore type and can create Diggables
        // before its mark call. A preview must skip that entire native effect.
        internal static bool ConstructionEffectPrefix(Constructable __instance)
            => __instance != null && __instance.gameObject.GetComponent<EntityPreview>() == null;

        internal static IEnumerable<CodeInstruction> IsolateNativeMark(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            CodeInstruction[] body = instructions.ToArray();
            ValidateNativeEffect(__originalMethod, body);
            bool construction = __originalMethod.DeclaringType == typeof(Constructable);
            MethodInfo wrapper = AccessTools.Method(typeof(NativeUprootProposalIngress), construction ? nameof(RunConstructionMark) : nameof(RunNativeMark));
            foreach (CodeInstruction instruction in body)
            {
                if (instruction.Calls(MarkMethod))
                {
                    if (construction)
                    {
                        var owner = new CodeInstruction(OpCodes.Ldarg_0);
                        owner.labels.AddRange(instruction.labels); instruction.labels.Clear();
                        owner.blocks.AddRange(instruction.blocks); instruction.blocks.Clear();
                        yield return owner;
                    }
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = wrapper;
                }
                yield return instruction;
            }
        }

        internal static void ValidateProposal(MethodBase target, IEnumerable<CodeInstruction> instructions)
        {
            CodeInstruction[] body = instructions.ToArray();
            if (target.DeclaringType != typeof(Uprootable) || target.IsStatic || target is not MethodInfo method || method.ReturnType != typeof(void))
                throw new InvalidOperationException("Native uproot proposal target changed.");
            if (target.Name == nameof(Uprootable.MarkForUproot))
            {
                if (!target.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[] { typeof(bool) })
                    || body.Count(instruction => instruction.opcode == OpCodes.Stfld && instruction.operand is FieldInfo field
                        && field.DeclaringType == typeof(Uprootable) && field.Name == "isMarkedForUproot") != 1)
                    throw new InvalidOperationException("Native uproot mark signature or state write changed.");
            }
            else if (target.Name != "OnClickCancelUproot" || target.GetParameters().Length != 0
                || body.Count(instruction => instruction.operand is MethodInfo call && call.DeclaringType == typeof(Uprootable) && call.Name == "OnCancel") != 1)
                throw new InvalidOperationException("Native uproot cancel callback changed.");
        }

        internal static void ValidateNativeEffect(MethodBase target, IEnumerable<CodeInstruction> instructions)
        {
            CodeInstruction[] body = instructions.ToArray();
            bool spawn = target.DeclaringType == typeof(Uprootable) && target.Name == "OnSpawn";
            bool construction = target.DeclaringType == typeof(Constructable) && target.Name == "PlaceDiggables";
            if ((!spawn && !construction) || target.IsStatic || target is not MethodInfo method || method.ReturnType != typeof(void)
                || target.GetParameters().Length != 0 || body.Count(instruction => instruction.Calls(MarkMethod)) != 1
                || spawn && !body.Any(instruction => instruction.opcode == OpCodes.Ldfld && instruction.operand is FieldInfo field
                    && field.DeclaringType == typeof(Uprootable) && field.Name == "isMarkedForUproot")
                || construction && !body.Any(instruction => instruction.opcode == OpCodes.Stfld && instruction.operand is FieldInfo field
                    && field.DeclaringType == typeof(Uprootable) && field.Name == nameof(Uprootable.choreTypeIdHash)))
                throw new InvalidOperationException("Native uproot restoration/construction callsite changed.");
        }
    }
}
