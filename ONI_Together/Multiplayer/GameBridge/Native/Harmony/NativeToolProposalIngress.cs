using System;
using System.Globalization;
using System.Threading;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.Composition;
using ONI_Together.Multiplayer.GameBridge.Native.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static partial class NativeToolProposalIngress
    {
        private static long _nextCausalSequence;
        private static readonly BuildingLifecycleProposalCodec Codec = new();

        internal static bool QueueDeconstructionPrefix(
            Deconstructable __instance,
            bool userTriggered)
        {
            if (!userTriggered)
                return true;
            return ShouldRunOriginal(
                BuildingLifecycleAction.QueueDeconstruction,
                __instance?.gameObject);
        }

        internal static bool CancelDeconstructionPrefix(Deconstructable __instance)
            => ShouldRunOriginal(
                BuildingLifecycleAction.CancelDeconstruction,
                __instance?.gameObject);

        internal static bool CancelConstructionPrefix(
            Constructable __instance,
            object __0)
        {
            _ = __0;
            return ShouldRunOriginal(
                BuildingLifecycleAction.CancelConstruction,
                __instance?.gameObject);
        }

        private static bool ShouldRunOriginal(
            BuildingLifecycleAction action,
            GameObject gameObject)
        {
            if (!NativeHarmonyBootstrap.TryGetToolIngressBindings(
                    out ToolHarmonyIngressBindings bindings,
                    out HarmonySyncBridge bridge))
                return true;

            HarmonyIngressBinding ingress = bindings.BuildingLifecycle(action);
            return bridge.Enter(ingress, () => Capture(action, gameObject))
                == HarmonyCallDisposition.RunOriginal;
        }

        private static NativeProposal Capture(
            BuildingLifecycleAction action,
            GameObject gameObject)
        {
            if (!NativeWorldProposalTargetCapture.TryCapture(
                    gameObject,
                    CommandScope.Building,
                    out SyncTargetId target))
                throw new InvalidOperationException(
                    "Native building lifecycle ingress could not capture its typed target.");

            var proposal = new BuildingLifecycleProposal(target, action);
            return new NativeProposal(
                NativeToolRegistrationIds.BuildingLifecycleProposal,
                NextCausalKey(),
                Codec.Encode(proposal));
        }

        private static string NextCausalKey()
        {
            long sequence = Interlocked.Increment(ref _nextCausalSequence);
            if (sequence <= 0)
                throw new InvalidOperationException(
                    "Native building lifecycle proposal sequence overflowed.");
            return ToolContractIds.BuildingLifecycleProposal + ":"
                + sequence.ToString(CultureInfo.InvariantCulture);
        }
    }
}
