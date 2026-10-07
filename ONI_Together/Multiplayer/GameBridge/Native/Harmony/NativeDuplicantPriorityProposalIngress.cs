using System;
using Database;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using ONI_Together.Multiplayer.GameBridge.Social;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class NativeDuplicantPriorityProposalIngress
    {
        private static readonly SocialProposalCodec<DuplicantPriorityProposal> Codec = new();
        [ThreadStatic] private static int _spawnDefaultsDepth;

        internal static void SpawnDefaultsPrefix(GameObject __0, out bool __state)
        {
            // Spawn callers initialize an inactive minion before SetActive.
            // JobsTableScreen also calls this method to reset existing live
            // minions; those calls remain player intents, one per chore group.
            __state = __0 != null && !__0.activeSelf;
            if (__state) _spawnDefaultsDepth++;
        }

        internal static Exception SpawnDefaultsFinalizer(Exception __exception, bool __state)
        {
            if (__state) _spawnDefaultsDepth--;
            return __exception;
        }

        internal static bool SetPersonalPriorityPrefix(
            ChoreConsumer __instance, ChoreGroup __0, int __1)
        {
            if (_spawnDefaultsDepth > 0) return true;
            if (!NativeHarmonyBootstrap.TryGetSocialIngressBindings(
                    out SocialHarmonyIngressBindings bindings, out HarmonySyncBridge bridge))
                return true;
            return bridge.Enter(bindings.DuplicantPriority,
                () => Capture(__instance, __0, __1)) == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal Capture(ChoreConsumer consumer, ChoreGroup group, int priority)
        {
            if (consumer == null || group == null)
                throw new InvalidOperationException("Native personal priority target or chore group is unavailable.");
            if (!NativeWorldProposalTargetCapture.TryCapture(
                    consumer.gameObject, CommandScope.Entity, out SyncTargetId target))
                throw new InvalidOperationException("Native personal priority could not capture its duplicant target.");
            return new NativeProposal(SocialContractIds.DuplicantPriorityProposal,
                NativeProposalCausalKeys.Next(SocialContractIds.DuplicantPriorityProposal),
                Codec.Encode(new DuplicantPriorityProposal(target, group.Id, priority)));
        }
    }
}
