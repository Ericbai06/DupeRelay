using System;
using System.Reflection;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeSkillMasteryProposalIngress
    {
        private static readonly SocialProposalCodec<SkillMasteryProposal> Codec = new();
        private static readonly FieldInfo Dirty = AccessTools.Field(typeof(SkillsScreen), "dirty");

        internal static void Install(HarmonyLib.Harmony harmony, MethodInfo target)
        {
            Validate(target, PatchProcessor.GetOriginalInstructions(target));
            harmony.Patch(target,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeSkillMasteryProposalIngress), nameof(MasterSkillPrefix))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(NativeSkillMasteryProposalIngress), nameof(MasterSkillPostfix))));
            NativeHarmonyIngressValidator.RecordProposalPrefix(harmony, target,
                AccessTools.Method(typeof(NativeSkillMasteryProposalIngress), nameof(MasterSkillPrefix)));
        }

        internal static void Validate(MethodBase target, IEnumerable<CodeInstruction> instructions)
        {
            if (target?.DeclaringType != typeof(MinionResume) || target.Name != nameof(MinionResume.MasterSkill)
                || target.IsStatic || target.IsGenericMethod || target.GetParameters().Length != 1
                || target.GetParameters()[0].ParameterType != typeof(string)
                || target is not MethodInfo method || method.ReturnType != typeof(void)
                || Dirty == null || Dirty.FieldType != typeof(bool) || !Dirty.IsPrivate)
                throw new InvalidOperationException("Native skill mastery method or presentation field changed.");
            int masteryWrites = 0, perkCalls = 0, eventCalls = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldfld && instruction.operand is FieldInfo field
                    && field.DeclaringType == typeof(MinionResume) && field.Name == "MasteryBySkillID"
                    && field.FieldType == typeof(Dictionary<string, bool>)) masteryWrites++;
                if (instruction.operand is MethodInfo call && call.DeclaringType == typeof(MinionResume))
                {
                    if (call.Name == "ApplySkillPerksForSkill") perkCalls++;
                    if (call.Name == "TriggerMasterSkillEvents") eventCalls++;
                }
            }
            if (masteryWrites != 1 || perkCalls != 1 || eventCalls != 1)
                throw new InvalidOperationException("Native skill mastery effects no longer match the verified body.");
        }

        internal static void MasterSkillPostfix(bool __runOriginal)
        {
            if (!__runOriginal) return;
            // SkillsScreen does not subscribe to the native skill event. Defer
            // its refresh to its own render Update; do not rebuild widgets or
            // run hat-selection callbacks inside the canonical mutation.
            try
            {
                SkillsScreen screen = UnityEngine.Object.FindAnyObjectByType<SkillsScreen>();
                if (screen != null && screen.IsActive()) Dirty.SetValue(screen, true);
            }
            catch (Exception failure)
            {
                Diagnostics.ProductionLog.WarnEverySeconds("skill-mastery.presentation", 5.0,
                    () => "Skill display refresh deferred: " + failure.Message);
            }
        }


        internal static bool MasterSkillPrefix(MinionResume __instance, string __0)
        {
            if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
                    out SocialHarmonyIngressBindings bindings, out HarmonySyncBridge bridge))
                return true;
            // Enter decides execution before evaluating capture. An already
            // authorized native mutation must consume its exact permit even
            // when local UI state has changed since proposal submission.
            return bridge.Enter(bindings.SkillMastery,
                () => Capture(__instance, __0)) == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal Capture(MinionResume resume, string skillId)
        {
            if (resume == null || string.IsNullOrWhiteSpace(skillId))
                throw new InvalidOperationException("Native skill mastery target or skill id is unavailable.");
            if (!NativeWorldProposalTargetCapture.TryCapture(
                    resume.gameObject, CommandScope.Entity, out SyncTargetId target))
                throw new InvalidOperationException("Native skill mastery could not capture its duplicant target.");
            return new NativeProposal(SocialContractIds.SkillMasteryProposal,
                NativeProposalCausalKeys.Next(SocialContractIds.SkillMasteryProposal),
                Codec.Encode(new SkillMasteryProposal(target, skillId)));
        }
    }
}
